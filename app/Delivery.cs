using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using System.Security.Cryptography;

partial class Pilot {
    static readonly string ConsoleProject=SingleProject.Replace("WinExe","Exe")
        .Replace("<UseWindowsForms>true</UseWindowsForms>","");
    static bool ConsoleGoal(string goal)=>Regex.IsMatch(goal,@"(?i)\b(?:конзол(?:на|но|ен|ата|ното|ния|ни)|командния ред|команден ред|стандартен вход|стандартния вход|stdin|cli|console app\w*|command.line)\b")
        &&!Regex.IsMatch(goal,@"(?i)\b(?:без конзол\w*|не (?:е )?конзол\w*|windows forms|winforms|с графичен интерфейс)\b");
    static bool ConsoleFolder(string? path)=>path!=null&&PilotProject(path)&&new[]{ConsoleProject,DbProject(ConsoleProject)}.Any(x=>File.ReadAllText(Path.Combine(path,"MyApp.csproj")).ReplaceLineEndings().Trim()==x.ReplaceLineEndings().Trim());
    static string StackName(bool terminal)=>terminal?"C# · .NET 10 · конзола":"C# · .NET 10 · Windows Forms";
    static string DeliverySummary(string exe){
        var folder=Path.GetDirectoryName(exe)!;
        bool setup=File.Exists(Path.Combine(folder,"MyAppSetup.exe"));
        return (File.Exists(Path.Combine(folder,"README.md"))?"\nДокументация • "+Path.Combine(folder,"README.md"):"")+
            (setup?"\nИнсталатор • "+Path.Combine(folder,"MyAppSetup.exe")+"\nЗа частно хранилище в GitHub напиши /publish ИмеНаПроект.":"\nНяма създаден инсталатор.");
    }

    // Only the two payload resources are variable. Generated source is never compiled into setup.
    const string InstallerSource="""
    using System;
    using System.IO;
    using System.Reflection;
    using System.Windows.Forms;
    using System.Security.Cryptography;
    using System.Diagnostics;
    class Installer {
        static Stream Resource(string name){return Assembly.GetExecutingAssembly().GetManifestResourceStream(name);}
        static string Hash(Stream f){using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(f)).Replace("-","");}
        static string Install(string root){
            string id;
            using(var src=Resource("MyApp.exe"))id=Hash(src).Substring(0,16);
            Directory.CreateDirectory(root);
            string target=Path.Combine(root,"MyApp-"+id);
            if(Directory.Exists(target))throw new IOException("Версията вече има папка. Провери "+target);
            string stage=Path.Combine(root,Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stage);
            try{
                foreach(var name in new[]{"MyApp.exe","README.md"}){
                    var file=Path.Combine(stage,name);
                    using(var src=Resource(name))using(var dst=new FileStream(file,FileMode.CreateNew,FileAccess.Write))src.CopyTo(dst);
                    using(var src=Resource(name))using(var dst=File.OpenRead(file))
                        if(Hash(src)!=Hash(dst))throw new IOException("Грешка при проверката на "+name);
                }
                Directory.Move(stage,target);
                return target;
            }finally{if(Directory.Exists(stage))Directory.Delete(stage,true);}
        }
        [STAThread] static int Main(){
            Application.EnableVisualStyles();
            try{
                var root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","LocalPilot Apps");
                if(MessageBox.Show("Да инсталирам ли MyApp за текущия потребител в отделна папка в "+root+"?\nНужен е .NET 10 Desktop Runtime за Windows x64. Програмата няма да се стартира автоматично.","Инсталиране на MyApp",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return 2;
                var dir=Install(root);
                if(MessageBox.Show("Инсталирах MyApp в "+dir+".\nДа отворя ли папката?","MyApp",MessageBoxButtons.YesNo)==DialogResult.Yes)
                    Process.Start(new ProcessStartInfo(dir){UseShellExecute=true});
                return 0;
            }catch(Exception e){MessageBox.Show(e.Message,"MyApp");return 1;}
        }
    }
    """;
    static async Task Package(string dest,string task,bool terminal,string[] sources,TestResult? test,WorkPlan? work,CancellationToken ct){
        var docs=Path.Combine(dest,"README.md");
        var report=Path.Combine(dest,"requirements.txt");
        var run=terminal?"Стартирай .\\MyApp.exe от PowerShell. Програмата използва стандартен вход и изход.":"Отвори MyApp.exe, за да стартираш графичния интерфейс.";
        var info=new StringBuilder("# MyApp\n\n").AppendLine(StackName(terminal)).AppendLine("\n## Задача");
        void Quote(string value){
            foreach(var line in LinesOf(value))info.AppendLine("    "+line.Replace("\0",""));
        }
        Quote(task);
        info.AppendLine("\n## Стартиране\n\nWindows x64 с .NET 10 Desktop Runtime. "+run)
            .AppendLine("\nMyAppSetup.exe инсталира отделно копие за текущия потребител в %LOCALAPPDATA%\\Programs\\LocalPilot Apps. За премахване затвори програмата и изтрий само нейната папка.")
            .AppendLine("\n## Сглобяване от изходния код\n\nС .NET 10 SDK изпълни в папката на проекта\n\n    dotnet publish MyApp.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true")
            .AppendLine("\nФайлове: "+string.Join(", ",sources)).AppendLine("\n## Проверки");
        Quote(test?.Summary??"Няма потвърден функционален тест.");
        if(test!=null)Quote(Clip(test.Log,2400));
        if(File.Exists(report))Quote(File.ReadAllText(report));
        await File.WriteAllTextAsync(docs,info.ToString(),ct);
        work?.Mark("docs","ok","Документация · README.md");
        await MakeInstaller(dest,work,ct);
    }
    static string PackageIdentity(string folder,IEnumerable<string> names){
        return string.Join("\n",names.Order(StringComparer.Ordinal).Select(name=>{
            using var stream=File.OpenRead(Path.Combine(folder,name));
            return name+" "+Convert.ToHexString(SHA256.HashData(stream));
        }));
    }
    static async Task MakeInstaller(string dest,WorkPlan? work,CancellationToken ct,Script? script=null){
        var payload=script?.File??"MyApp.exe";
        if(payload is not ("MyApp.exe" or "main.py" or "main.js"))throw new InvalidDataException();
        work?.Mark("package","active","Създавам MyAppSetup.exe");
        var stage=Directory.CreateTempSubdirectory("LP-setup-").FullName;
        try{
            foreach(var name in new[]{payload,"README.md"})File.Copy(Path.Combine(dest,name),Path.Combine(stage,name));
            var source=script==null?InstallerSource:InstallerSource.Replace("MyApp.exe",payload)
                .Replace(".NET 10 Desktop Runtime за Windows x64",ScriptName(script));
            File.WriteAllText(Path.Combine(stage,"Setup.cs"),source,new UTF8Encoding(true));
            var compiler=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"Microsoft.NET","Framework64","v4.0.30319","csc.exe");
            if(!File.Exists(compiler))throw new IOException("Липсва компилаторът на .NET Framework 4.x.");
            var start=new ProcessStartInfo(compiler,$"/noconfig /nologo /target:winexe /platform:x64 /r:System.dll /r:System.Windows.Forms.dll /resource:{payload},{payload} /resource:README.md,README.md /out:MyAppSetup.exe Setup.cs"){
                WorkingDirectory=stage,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true
            };
            using var p=Process.Start(start)!;
            var log=p.StandardOutput.ReadToEndAsync();
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(1));
            try{await p.WaitForExitAsync(timeout.Token);}
            catch(OperationCanceledException){if(!p.HasExited)p.Kill();ct.ThrowIfCancellationRequested();throw new IOException("Изтече времето за инсталатора.");}
            if(p.ExitCode!=0)throw new IOException("Грешка при пакетиране. "+Clip(await log,400));
            string[] sources=script==null?AppSources(dest).Select(f=>Path.GetFileName(f)).Append("MyApp.csproj").ToArray():[payload];
            var manifest=PackageIdentity(dest,sources.Append("README.md"))+"\n"+PackageIdentity(stage,["MyAppSetup.exe"]);
            File.Move(Path.Combine(stage,"MyAppSetup.exe"),Path.Combine(dest,"MyAppSetup.exe"));
            File.WriteAllText(Path.Combine(dest,".lp-package"),manifest);
            work?.Mark("package","ok","Инсталатор · MyAppSetup.exe");
        }finally{try{Directory.Delete(stage,true);}catch(IOException){}}
    }
}
