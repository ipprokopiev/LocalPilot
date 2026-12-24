using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
partial class Pilot {
    static bool IsTest(string text)=>Regex.IsMatch(text.Trim(),@"^/test(?:\s|$)",RegexOptions.IgnoreCase);
    sealed record CheckedProject(bool Ok,bool Repairable,string Summary,string Details,string Report);
    static bool IsDotNet(List<SourceFile> files)=>files.Any(f=>f.Relative.EndsWith(".csproj",StringComparison.OrdinalIgnoreCase));
    static bool IsSuite(string file)=>Regex.IsMatch(File.ReadAllText(file),@"(?i)<IsTestProject>\s*true|Microsoft\.NET\.Test\.Sdk|MSTest\.Sdk|xunit\.runner|NUnit3TestAdapter");
    static bool TestSource(string path)=>Regex.IsMatch(path,@"(?i)(^|/|\.)(tests?|specs?|unittests|integrationtests)(/|\.|$)|Tests?\.cs$");
    static void CopyForTest(string source,string target,List<Change> changes,CancellationToken ct){
        long total=0;int count=0;
        var options=new EnumerationOptions{AttributesToSkip=FileAttributes.System,IgnoreInaccessible=false};
        void Walk(string inputPath,string outputPath){
            if(Linked(inputPath))throw new IOException("Символна връзка в папката на проекта.");
            Directory.CreateDirectory(outputPath);
            foreach(var entry in new DirectoryInfo(inputPath).EnumerateFileSystemInfos("*",options)){
                ct.ThrowIfCancellationRequested();
                string dest=Path.Combine(outputPath,entry.Name);
                if(entry.Attributes.HasFlag(FileAttributes.ReparsePoint))continue;
                if(entry is DirectoryInfo sub){
                    if(!IgnoreFolders.Contains(entry.Name)&&entry.Name is not (".git" or ".vs" or ".idea" or ".svn")&&!entry.FullName.Equals(target,StringComparison.OrdinalIgnoreCase))Walk(sub.FullName,dest);
                }else if(entry is FileInfo f){
                    if(++count>25000||(total+=f.Length)>400_000_000)throw new IOException("Избери по-малка папка с проекта.");
                    File.Copy(f.FullName,dest);
                }
            }
        }
        Walk(source,target);
        foreach(var c in changes){
            var dest=Path.Combine(target,c.File.Relative);
            if(!File.ReadAllBytes(dest).AsSpan().SequenceEqual(c.File.Bytes(c.File.Text)))throw new IOException("Променен файл • "+c.File.Relative);
            File.SetAttributes(dest,FileAttributes.Normal);File.WriteAllBytes(dest,c.File.Bytes(c.Fix.Code));
        }
    }
    async Task<CheckedProject> CheckProject(string path,List<Change> changes,string task,CancellationToken ct,TestSession session,Script? script){
        var tmp=Directory.CreateTempSubdirectory("PilotTest-");
        var copy=Path.Combine(tmp.FullName,"src");
        string reportDir=Path.Combine(root,"TestReports");Directory.CreateDirectory(reportDir);
        var report=Path.Combine(reportDir,DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")[..6]+".txt");
        var summary=new List<string>();
        var output=new StringBuilder();
        void Note(string line){summary.Add(line);Journal(line);output.AppendLine(line);}
        CheckedProject Finish(bool passed,bool repairable,string details){
            string clean=details.Replace(copy+Path.DirectorySeparatorChar,"",StringComparison.OrdinalIgnoreCase);
            File.WriteAllText(report,output.ToString()+"\n"+clean);
            return new(passed,repairable,string.Join("\n",summary),clean[..Math.Min(clean.Length,2300)],report);
        }
        try{
            SetStage("Подготвям работно копие на проекта…");
            await Task.Run(()=>CopyForTest(path,copy,changes,ct),ct);
            string Hints(string source)=>string.Join("\n",File.ReadLines(source).Where(l=>Regex.IsMatch(l,@"(?i)ReadLine|Console\.Read|input\(|stdin|readline|usage:")&&!Regex.IsMatch(l,@"(?i)password|token|key|secret")).Take(6).Select(l=>Clip(l,130)));
            if(script!=null){
                SetStage("Планирам проверки • "+script.File);
                string src=Path.Combine(copy,script.File);
                if(script.Runtime=="exe"){
                    bool gui;
                    using(var reader=new System.Reflection.PortableExecutable.PEReader(File.OpenRead(src))){
                        var subsystem=reader.PEHeaders.PEHeader?.Subsystem;
                        if(subsystem is not (System.Reflection.PortableExecutable.Subsystem.WindowsGui or System.Reflection.PortableExecutable.Subsystem.WindowsCui))throw new NoCoverage("Неподдържан тип EXE.");
                        gui=subsystem==System.Reflection.PortableExecutable.Subsystem.WindowsGui;
                    }
                    var run=gui?await Task.Run(()=>WindowTests.Run(src,task,ct,session,script.File),ct):
                        await session.ConsoleTest(script.File,src,null,task,"",ct);
                    Note(run.Summary);output.AppendLine(run.Log);
                    if(!run.Passed)Note("За поправка избери папката с изходния код.");
                    return Finish(run.Passed,false,run.Failure);
                }
                var test=await session.ConsoleTest(script.File,RuntimePath(script.Runtime),src,task,Hints(src),ct);
                Note(test.Summary);output.AppendLine(test.Log);
                return Finish(test.Passed,!test.Passed,test.Failure);
            }
            var projects=Directory.GetFiles(copy,"*.csproj",SearchOption.AllDirectories);
            if(projects.Length==0||projects.Length>30)throw new IOException("Избери папка с 1 до 30 проекта .csproj.");
            var suites=projects.Where(IsSuite).ToArray();
            foreach(var proj in projects){
                var relative=Path.GetRelativePath(copy,proj);
                SetStage("Компилирам "+relative+"…");
                var build=await Dot(copy,ct,"build",relative,"-c","Release","--nologo","-p:NuGetAudit=false","-p:UseAppHost=true");
                output.AppendLine(build.log);
                if(build.code!=0){
                    Note("Неуспешна компилация • "+relative);
                    var lines=build.log.Split('\n').Where(x=>x.Contains("error ",StringComparison.OrdinalIgnoreCase)).Distinct().Take(8);
                    return Finish(false,build.log.Contains("error CS"),lines.Any()?string.Join("\n",lines):build.log);
                }
                Note("Компилиран • "+relative);
            }
            int tests=0;
            foreach(string suite in suites){
                SetStage("Изпълнявам тестовете в "+Path.GetFileName(suite)+"…");
                var results=Directory.CreateDirectory(Path.Combine(tmp.FullName,Guid.NewGuid().ToString("N"))).FullName;
                var run=await Dot(copy,ct,"test",Path.GetRelativePath(copy,suite),"-c","Release","--no-build","--no-restore","--logger","trx","--results-directory",results);
                output.AppendLine(run.log);
                var records=Directory.GetFiles(results,"*.trx",SearchOption.AllDirectories).SelectMany(f=>XDocument.Load(f).Descendants().Where(x=>x.Name.LocalName=="UnitTestResult")).ToList();
                int passed=records.Count(r=>(string?)r.Attribute("outcome")=="Passed");
                var failed=records.Where(r=>(string?)r.Attribute("outcome") is not ("Passed" or "NotExecuted")).ToList();
                tests+=passed;
                Note($"{Path.GetFileName(suite)} • {passed}/{records.Count} успешни теста");
                if(run.code!=0||failed.Count>0){
                    var detail=string.Join("\n",failed.Select(r=>r.Attribute("testName")?.Value+" "+r.Value));
                    return Finish(false,failed.Count>0,detail.Length>0?detail:run.log);
                }
                if(passed==0)Note("Не са отчетени изпълнени тестове.");
            }
            bool ran=false;
            foreach(var proj in projects.Except(suites)){
                var xml=File.ReadAllText(proj);
                bool gui=Regex.IsMatch(xml,@"(?i)<UseWindowsForms>\s*true|<OutputType>\s*WinExe");
                if(!Regex.IsMatch(xml,@"(?i)<OutputType>\s*(Win)?Exe")||!gui&&!Regex.IsMatch(xml,@"(?i)<OutputType>\s*Exe\s*</OutputType>"))continue;
                var assembly=Regex.Match(xml,@"(?i)<AssemblyName>([\w. -]+)</AssemblyName>");
                var file=(assembly.Success?assembly.Groups[1].Value:Path.GetFileNameWithoutExtension(proj))+".exe";
                string bin=Path.Combine(Path.GetDirectoryName(proj)!,"bin","Release");
                var candidates=Directory.Exists(bin)?Directory.GetFiles(bin,file,SearchOption.AllDirectories):[];
                if(candidates.Length!=1){Note("Няма еднозначен EXE за UI тест • "+file);continue;}
                var goal=task+" "+file+" "+Path.GetFileName(path);
                var id=Path.GetRelativePath(copy,proj);
                SetStage("Планирам тестове • "+file);
                var entry=Path.Combine(Path.GetDirectoryName(proj)!,"Program.cs");
                var result=gui?await Task.Run(()=>WindowTests.Run(candidates[0],goal,ct,session,id),ct):
                    await session.ConsoleTest(id,candidates[0],null,task,File.Exists(entry)?Hints(entry):"",ct);
                ran=true;
                Note(result.Summary);output.AppendLine(result.Log);
                if(!result.Passed)return Finish(false,true,result.Failure);
            }
            if(tests==0&&!ran)Note("Само компилация. Няма изпълнени функционални тестове.");
            if(TestKind(task)!=CheckKind.Window&&!ran)return Finish(false,false,"Не откривам изпълним WinForms проект за заявения тест.");
            return Finish(true,false,"");
        }catch(NoCoverage e){
            Note("Без функционална проверка • "+e.Message);
            return Finish(false,false,e.Message);
        }finally{
            try{if(tmp.Exists)tmp.Delete(true);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
}
