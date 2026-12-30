using System.Diagnostics;
using System.Text;
static class StudioChecks{
    [STAThread] static void Main(){
        ApplicationConfiguration.Initialize();Pilot.CheckStudio();
    }
}
partial class Pilot{
    internal static void CheckStudio(){
        var settings=TestConfigPath();
        root=Directory.CreateTempSubdirectory("LP-Studio-").FullName;
        Console.WriteLine(root);
        File.Copy(settings,ModelFile);
        var target=TestWorker(Access());
        using var lan=TeamHttp(target.Address);
        api=lan;
        using var form=new Pilot{ShowInTaskbar=false,Opacity=0};Exception? error=null;bool done=false;
        form.Shown+=async(_,_)=>{
            try{
                form.Hide();form.detect.Stop();await form.SampleResources();
                using var limit=new CancellationTokenSource(TimeSpan.FromMinutes(40));
                var ct=limit.Token;
                string modelId=target.Model;
                Console.WriteLine("LAN "+target.Label());

                routineApi.Value=lan;await ValidateWorker(target,ct);
                string q="/exe /studio Направи конзолна складова програма. One command per line until EOF, one response per command, no prompts. ADD sku qty adds stock; CLIENT name registers customer; SELL name sku qty invoices and reduces stock for registered client with sufficient stock. Positive integers only. Print OK on success or ERROR without changes on failure. STOCK sku prints quantity or 0. REPORT prints invoice count. Persist stock, clients and numbered invoice details in warehouse.json in working directory after changes and reload on startup. Keep code compact.";
                Console.WriteLine(q);
                var plan=new WorkPlan(form,modelId,q);
                form.StartMonitor(modelId);
                if(Environment.GetEnvironmentVariable("LP_TEST_EXAM")=="1")Console.WriteLine(await form.RunExam(target,ct));
                await plan.Begin(false,false,false,ct);
                var output=Directory.CreateDirectory(Path.Combine(root,"output")).FullName;
                var exe=await BuildProgram(q,modelId,output,ct,Console.WriteLine,diagnostic:Console.WriteLine,
                    allowTest:src=>{
                        File.WriteAllText(Path.Combine(root,"generated.txt"),src);
                        if(System.Text.RegularExpressions.Regex.IsMatch(src,@"(?i)\bProcess\s*\.|new\s+Process\b|ProcessStartInfo|DllImport|HttpClient|WebClient|System\.Net|RegistryKey|File\.Delete|Directory\.Delete|System\.Reflection|unsafe\b"))throw new Exception("Unexpected API");
                        return true;
                    },session:new TestSession(modelId,(title,text)=>{Console.WriteLine(text);return true;}),work:plan,decide:(_,_,_)=>throw new Exception("No manual rewrite"));
                Console.WriteLine("EXE "+exe);
                string project=Path.GetDirectoryName(exe)!;
                if(!File.Exists(Path.Combine(project,"architecture.json"))||AppSources(project).Length<2||
                    File.Exists(Path.Combine(project,"warehouse.json")))throw new Exception("Missing modules or test data leak");
                Console.WriteLine("PASS clean multi-file delivery");
                string db=Directory.CreateDirectory(Path.Combine(root,"acceptance")).FullName;
                async Task Verify(string input,string expected){
                    using var p=Process.Start(new ProcessStartInfo(exe){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=db,RedirectStandardInput=true,RedirectStandardOutput=true})!;
                    using var stop=new CancellationTokenSource(10000);
                    try{
                        p.StandardInput.WriteLine(input);p.StandardInput.Close();
                        var actual=await p.StandardOutput.ReadToEndAsync(stop.Token);await p.WaitForExitAsync(stop.Token);
                        if(p.ExitCode!=0||actual.Trim().ReplaceLineEndings("\n")!=expected)throw new Exception("Unexpected output "+actual);
                        Console.WriteLine("PASS "+actual.Trim().ReplaceLineEndings(" "));
                    }finally{if(!p.HasExited)p.Kill(true);}
                }
                await Verify("ADD PLA 10\nADD PLA 5\nCLIENT Ana\nSELL Ana PLA 4\nSTOCK PLA\nREPORT","OK\nOK\nOK\nOK\n11\n1");
                await Verify("STOCK PLA\nSELL Ana PLA 12\nSELL Ana PLA -1\nSELL Bob PLA 1\nSTOCK PLA\nREPORT","11\nERROR\nERROR\nERROR\n11\n1");
                await Verify("ADD ABS 7\nSELL Ana ABS 7\nSTOCK ABS\nSTOCK PLA\nREPORT","OK\nOK\n0\n11\n2");
                await Verify("REPORT\nSTOCK ABS\nSTOCK PLA\nADD ABS 0\nADD PLA -1\nSTOCK PLA","2\n0\n11\nERROR\nERROR\n11");
                Console.WriteLine(File.ReadAllText(Path.Combine(db,"warehouse.json")));
                done=true;Console.WriteLine("PASS live Ollama warehouse");
            }catch(Exception e){Console.WriteLine(e);error=e;}
            finally{form.Close();}
        };
        Application.Run(form);if(!done||error!=null)Environment.ExitCode=1;
    }
}
