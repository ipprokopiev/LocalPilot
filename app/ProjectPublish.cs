using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

partial class Pilot {
    bool publishing;
    static string[] PublicationFiles(string folder){
        if(!Directory.Exists(folder)||Linked(folder))return [];
        if(PilotProject(folder))return ["README.md","MyApp.csproj",..AppSources(folder).Select(p=>Path.GetFileName(p))];
        var scripts=new[]{"main.js","main.py"}.Where(f=>File.Exists(Path.Combine(folder,f))).ToArray();
        return scripts.Length==1&&File.Exists(Path.Combine(folder,".lp-package"))?["README.md",scripts[0]]:[];
    }
    static bool PublishCommand(string text)=>Regex.IsMatch(text.Trim(),@"(?i)^/publish(?:\s|$)");
    static async Task<string> PublishSnapshot(string folder,string account,string name,
        Func<string,string,bool> confirm,Func<string[],string?,Task<string>> gh){
        if(!Regex.IsMatch(name,@"\A[A-Za-z0-9][A-Za-z0-9_-]{0,69}\z")||
           !Regex.IsMatch(account,@"\A[A-Za-z0-9-]{1,39}\z"))
            throw new InvalidDataException("Провери проекта и името на хранилището.");
        var repo=account+"/"+name;
        var stage=Directory.CreateTempSubdirectory("LP-publish-").FullName;
        bool created=false;
        try{
            var files=PublicationFiles(folder);
            if(files.Length==0)throw new InvalidDataException("Няма готов проект за публикуване.");
            var preview=new StringBuilder("MyAppSetup.exe\n");
            long total=0;
            foreach(string item in files.Append("MyAppSetup.exe")){
                var src=Path.Combine(folder,item);
                var dest=Path.Combine(stage,item);
                if(!File.Exists(src)||Linked(src)||new FileInfo(src).Length>(item.EndsWith(".exe")?512000000:1000000))
                    throw new InvalidDataException("Липсва или е неподходящ за качване файлът "+item+". Създай нова версия на проекта.");
                File.Copy(src,dest);
                if(item.EndsWith(".exe"))continue;
                total+=new FileInfo(dest).Length;
                if(total>3000000)throw new InvalidDataException("Кодът е прекалено голям за преглед в този прозорец.");
                preview.AppendLine("\n--- "+item+" ---").AppendLine(File.ReadAllText(dest));
            }
            var marker=Path.Combine(folder,".lp-package");
            if(!File.Exists(marker)||Linked(marker)||new FileInfo(marker).Length>65536||
                File.ReadAllText(marker)!=PackageIdentity(stage,files)+"\n"+PackageIdentity(stage,["MyAppSetup.exe"]))
                throw new InvalidDataException("Пакетът липсва или файловете са променени. Създай нов пакет преди публикуване.");
            if(!confirm(repo,preview.ToString()))return "Отказано. Не са изпратени файлове.";
            var result=await gh(["api","--method","POST","user/repos","--input","-"],JsonSerializer.Serialize(new{name,@private=true}));
            using var json=JsonDocument.Parse(result);
            if(!json.RootElement.GetProperty("private").GetBoolean()||json.RootElement.GetProperty("full_name").GetString()!=repo)
                throw new IOException("Хранилището не е потвърдено като частно.");
            created=true;
            foreach(var file in files){
                var data=Convert.ToBase64String(File.ReadAllBytes(Path.Combine(stage,file)));
                await gh(["api","--method","PUT","repos/"+repo+"/contents/"+file,"--input","-"],
                    JsonSerializer.Serialize(new{message="Add "+file,content=data}));
            }
            await gh(["release","create","v1.0.0",Path.Combine(stage,"MyAppSetup.exe"),"--repo",repo,"--title",name+" 1.0.0","--notes","Windows x64 · Виж README.md за изискванията."],null);
            return "Публикувах проекта и инсталатора в частно хранилище.\nhttps://github.com/"+repo;
        }catch(InvalidDataException){throw;}
        catch(Exception e){
            Diagnostics.Error("project.publish",e);
            return created?"Качването не завърши. Провери частично качените файлове в https://github.com/"+repo:
                "Не успях да потвърдя ново частно хранилище. Провери връзката, правата и дали името е свободно.";
        }finally{try{Directory.Delete(stage,true);}catch(IOException){}}
    }
    async Task PublishFromChat(){
        if(publishing){Inform("Вече има започнато публикуване.");return;}
        string command=input.Text.Trim();
        var match=Regex.Match(command,@"(?i)\A/publish\s+([a-z0-9][a-z0-9_-]{0,69})\z");
        if(!match.Success||photo!=null){Inform("Напиши /publish MyProject без прикачен файл. Използвай латински букви, цифри, тире или долна черта.");return;}
        var path=ProjectPath;
        if(recentApp==null&&!projectChosen){Inform("Първо отвори разговор със създадено от LocalPilot приложение.");return;}
        var key=ChatKey;
        publishing=true;
        try{
            var account=await Support.Account();
            if(IsDisposed||key!=ChatKey||ProjectPath!=path)return;
            if(account==null){Inform("За публикуване инсталирай GitHub CLI от https://cli.github.com и влез чрез gh auth login.");return;}
            if(input.Text.Trim()!=command)return;
            input.Clear();Say("ТИ",command);
            var outcome=await PublishSnapshot(path,account,match.Groups[1].Value,(repo,preview)=>
                AskUser(Notice.Access,"Да публикувам ли в GitHub?","Ново частно хранилище "+repo+". Ще изпратя кода, документацията със задачата и тестовите данни и MyAppSetup.exe. Провери за лични данни и ключове.","Публикувай","MyAppSetup.exe",preview),Support.Gh);
            if(!IsDisposed&&key==ChatKey){Say("LocalPilot",outcome);history.Add(new("user",command));history.Add(new("assistant",outcome));Persist();}
            else if(!IsDisposed)Inform(outcome);
        }catch(Exception e){if(!IsDisposed)Inform(e.Message,true);}
        finally{publishing=false;}
    }
}
