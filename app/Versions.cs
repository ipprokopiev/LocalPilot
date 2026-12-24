using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Security.Cryptography;

partial class Pilot {
    record RevisionInfo(string Hash,string Date,string Label){
        public override string ToString()=>Date+"    "+Hash[..7]+"    "+Label;
    }
    static string Vault(ProjectLog b){
        if(!Guid.TryParseExact(b.Id,"N",out _))throw new IOException("Невалиден проект.");
        return Path.Combine(root,"Versions89",b.Id);
    }
    static string Git(string cwd,string? repository,params string[] args){
        var executable=new[]{Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)+@"\Programs"}
            .Select(d=>Path.Combine(d,"Git","cmd","git.exe")).FirstOrDefault(File.Exists)??throw new IOException("Инсталирай Git for Windows от git-scm.com.");
        var start=new ProcessStartInfo(executable){WorkingDirectory=cwd,UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardOutput=true,RedirectStandardError=true,RedirectStandardInput=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
        foreach(var k in start.Environment.Keys.Where(k=>k.StartsWith("GIT_",StringComparison.OrdinalIgnoreCase)).ToArray())start.Environment.Remove(k);
        start.Environment["GIT_TERMINAL_PROMPT"]="0";
        void Arg(params string[] values){foreach(var v in values)start.ArgumentList.Add(v);}
        Arg("--no-pager","-c","color.ui=false","-c","core.quotepath=false","-c","core.fsmonitor=false");
        if(repository!=null){
            start.Environment["GIT_CONFIG_NOSYSTEM"]="1";start.Environment["GIT_CONFIG_GLOBAL"]="NUL";
            Arg("-c","core.autocrlf=false","-c","user.name=LocalPilot","-c","user.email=localpilot@localhost","-c","core.hooksPath=NUL");
            if(args[0]!="init")Arg("--git-dir="+repository,"--work-tree="+cwd);
        }
        Arg(args);
        using var p=Process.Start(start)??throw new IOException("Git не стартира.");
        p.StandardInput.Close();
        var stdout=p.StandardOutput.ReadToEndAsync();var stderr=p.StandardError.ReadToEndAsync();
        if(!p.WaitForExit(45000)){p.Kill(true);throw new IOException("Git не отговаря.");}
        if(p.ExitCode!=0)throw new IOException(Clip(stderr.Result+" "+stdout.Result,1200));
        return stdout.Result;
    }
    static string Under(string dir,string key){
        if(key.Contains('\\')||key.Contains(':')||key.Split('/').Any(s=>s.Length==0||s.StartsWith('.')||s.EndsWith(' ')||s.EndsWith('.')||s.Any(char.IsControl))||
           !SourceTypes.Contains(Path.GetExtension(key)))throw new IOException("Невалиден път в архива.");
        var file=Path.GetFullPath(Path.Combine(dir,key));
        if(!file.StartsWith(Path.TrimEndingDirectorySeparator(dir)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new IOException("Невалиден път.");
        var ancestor=file;
        while(!Path.Exists(ancestor))ancestor=Path.GetDirectoryName(ancestor)??throw new IOException("Липсва папка.");
        if(Linked(ancestor))throw new IOException("Символна връзка • "+key);
        return file;
    }
    static Dictionary<string,byte[]> Sources(ProjectLog b){
        if(!ValidFolder(b.Folder))throw new IOException("Избери съществуващ проект.");
        if(b.Generated&&!PilotProject(b.Folder))throw new IOException("Структурата на проекта е променена.");
        var files=IndexProject(b.Folder,default).Where(f=>!b.Generated||AppFile(f.Relative))
            .ToDictionary(f=>f.Relative,f=>f.Bytes(f.Text),StringComparer.OrdinalIgnoreCase);
        if(files.Count==0||b.Generated&&(!PilotProject(b.Folder)||files.Count!=AppSources(b.Folder).Length+1))throw new IOException("Няма достатъчно поддържани изходни файлове.");
        return files;
    }
    static List<RevisionInfo> Versions(ProjectLog b){
        var repo=Vault(b);
        if(!File.Exists(Path.Combine(repo,"HEAD")))return [];
        return Git(repo,repo,"log","--all","--date=format-local:%d.%m.%Y %H:%M","--format=%H%x09%ad%x09%s")
            .Split('\n',StringSplitOptions.RemoveEmptyEntries).Select(l=>l.Split('\t',3)).Where(p=>p.Length==3)
            .Select(p=>new RevisionInfo(p[0],p[1],p[2].TrimEnd())).ToList();
    }
    static readonly object versionLock=new();
    static void SnapshotCode(ProjectLog b,string title,Dictionary<string,byte[]>? source=null,bool force=false){
        lock(versionLock){
            var files=source??Sources(b);
            var repo=Vault(b);Directory.CreateDirectory(repo);
            if(Linked(repo))throw new IOException("Невалидно хранилище.");
            if(!File.Exists(Path.Combine(repo,"HEAD")))Git(repo,repo,"init","--bare","--initial-branch=main",repo);
            string stage=Path.Combine(repo,"capture-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stage);
            try{
                foreach(var (key,data) in files){
                    var target=Under(stage,key);Directory.CreateDirectory(Path.GetDirectoryName(target)!);File.WriteAllBytes(target,data);
                }
                Git(stage,repo,"add","-f","-A","--",".");
                if(!force&&Git(stage,repo,"diff","--cached","--name-only").Trim()=="")return;
                string exe=Path.Combine(b.Folder,"MyApp.exe");
                string digest="";
                if(b.Generated&&File.Exists(exe)&&!Linked(exe)){using var stream=File.OpenRead(exe);digest=Convert.ToHexString(SHA256.HashData(stream));}
                Git(stage,repo,"commit","--allow-empty","-m",Clip(Regex.Replace(title,@"\s+"," "),130),"-m",b.Folder+"\n"+digest);
            }finally{
                if(Path.GetDirectoryName(Path.GetFullPath(stage))==repo&&!Linked(stage))Directory.Delete(stage,true);
            }
        }
    }
    static Dictionary<string,byte[]> Extract(ProjectLog b,RevisionInfo version){
        string repo=Vault(b),zip=Path.Combine(repo,Guid.NewGuid().ToString("N")+".zip");
        if(!Regex.IsMatch(version.Hash,"^[0-9a-f]{40,64}$"))throw new IOException("Невалидна версия.");
        try{
            Git(repo,repo,"archive","--format=zip","--output="+zip,version.Hash);
            using var archive=ZipFile.OpenRead(zip);
            var data=new Dictionary<string,byte[]>(StringComparer.OrdinalIgnoreCase);long total=0;
            foreach(var item in archive.Entries.Where(i=>i.Name!="")){
                Under(b.Folder,item.FullName);
                if(item.Length>1000000||(total+=item.Length)>34000000)throw new IOException("Прекалено голям архив.");
                using var read=item.Open();var bytes=new byte[item.Length];read.ReadExactly(bytes);data.Add(item.FullName,bytes);
            }
            if(data.Count==0)throw new IOException("Празна версия.");
            return data;
        }finally{if(File.Exists(zip))File.Delete(zip);}
    }
    static string[] Delta(Dictionary<string,byte[]> a,Dictionary<string,byte[]> b)=>a.Keys.Union(b.Keys,StringComparer.OrdinalIgnoreCase)
        .Where(k=>!a.TryGetValue(k,out var x)||!b.TryGetValue(k,out var y)||!x.AsSpan().SequenceEqual(y)).ToArray();
    static void RestoreFiles(ProjectLog b,RevisionInfo target,Dictionary<string,byte[]> before,Dictionary<string,byte[]> after){
        if(Delta(before,Sources(b)).Length>0)throw new IOException("Файловете са променени. Сравни отново.");
        SnapshotCode(b,"Преди връщане към "+target.Hash[..7],before,true);
        if(b.Generated){
            var next=Path.Combine(Directory.GetParent(b.Folder)!.FullName,"MyApp-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")[..6]);
            Directory.CreateDirectory(next);
            foreach(var key in after.Keys.Where(AppFile))File.WriteAllBytes(Path.Combine(next,key),after[key]);
            if(!PilotProject(next))throw new IOException("Невалидна структура на MyApp.");
            var info=Git(Vault(b),Vault(b),"show","-s","--format=%b",target.Hash).ReplaceLineEndings("\n").Split('\n');
            if(info.Length>=2&&Regex.IsMatch(info[1],"^[0-9A-F]{64}$")&&Path.IsPathFullyQualified(info[0])&&!info[0].StartsWith(@"\\")){
                var exe=Path.Combine(info[0],"MyApp.exe");
                if(File.Exists(exe)&&!Linked(exe)){
                    using var stream=File.OpenRead(exe);
                    if(Convert.ToHexString(SHA256.HashData(stream))==info[1]){
                        stream.Position=0;using var dest=File.Create(Path.Combine(next,"MyApp.exe"));stream.CopyTo(dest);
                    }
                }
            }
            b.Folder=next;b.Files=after.Keys.Where(AppFile).ToList();return;
        }
        var changed=Delta(before,after);
        var stash=Path.Combine(root,"ProjectBackups",Guid.NewGuid().ToString("N"));
        var undo=new Stack<Action>();
        try{
            foreach(var key in changed){
                var file=Under(b.Folder,key);
                if(!before.TryGetValue(key,out var old)){
                    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                    using var stream=new FileStream(file,FileMode.CreateNew,FileAccess.Write);
                    undo.Push(()=>{if(File.ReadAllBytes(file).AsSpan().SequenceEqual(after[key]))File.Delete(file);});
                    stream.Write(after[key]);continue;
                }
                var src=new SourceFile(file,key,"",Encoding.UTF8,[]);
                if(!after.TryGetValue(key,out var data)){
                    CheckSource(src,old);var tmp=Path.Combine(stash,key);Directory.CreateDirectory(Path.GetDirectoryName(tmp)!);
                    File.Move(file,tmp);undo.Push(()=>File.Move(tmp,file));continue;
                }
                ReplaceSource(src,old,data);undo.Push(()=>ReplaceSource(src,data,old));
            }
            if(Delta(Sources(b),after).Length>0)throw new IOException("Разлика след записа.");
        }catch(Exception e){
            var failed=false;while(undo.TryPop(out var action))try{action();}catch{failed=true;}
            throw new IOException(e.Message+(failed?" Провери резервната версия.":" Записът е отменен."));
        }
    }
}
