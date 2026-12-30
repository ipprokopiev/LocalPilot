using System.Diagnostics;
using System.Text;
static class CalculatorChecks{
    [STAThread] static void Main(){
        ApplicationConfiguration.Initialize();Pilot.CheckCalculator();
    }
}
partial class Pilot{
    sealed class FirstCode:Exception{}
    static partial void TraceBrief(string raw)=>Console.WriteLine("RAW PLAN "+raw);
    static partial void TraceDataChoice(string caption,string request,string response){
        Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] {caption} | prompt: {request} | response: {response}");
    }
    internal static void CheckCalculator(){
        var settings=TestConfigPath();
        root=Directory.CreateTempSubdirectory("LP-Calc-").FullName;
        Console.WriteLine(root);
        File.Copy(settings,ModelFile);
        var target=TestWorker(Access());
        using var lan=TeamHttp(target.Address);
        api=lan;
        using var form=new Pilot{ShowInTaskbar=false,Opacity=0};Exception? error=null;bool done=false;
        form.Shown+=async(_,_)=>{
            try{
                form.Hide();form.detect.Stop();await form.SampleResources();
                using var limit=new CancellationTokenSource(TimeSpan.FromMinutes(60));
                var ct=limit.Token;
                string modelId=target.Model;
                Console.WriteLine("LAN "+target.Label());

                routineApi.Value=lan;await ValidateWorker(target,ct);
                if(Environment.GetEnvironmentVariable("LP_TEST_PLANNER") is {Length:>0} manager){
                    if(!Access()!.Models.Contains(manager))throw new Exception("Planner not configured");
                    await ValidateWorker(target with{Model=manager},ct);
                    form.profiles=[new(modelId,modelId,"",["completion"])];
                    if(manager!=modelId)form.profiles.Add(new(manager,manager,"",["completion"]));
                    if(Environment.GetEnvironmentVariable("LP_TEST_REPAIR_FALLBACK") is {Length:>0} backup){
                        if(!Access()!.Models.Contains(backup))throw new Exception("Reviewer not configured");
                        await ValidateWorker(target with{Model=backup},ct);
                        if(!form.profiles.Any(p=>p.Id==backup))form.profiles.Add(new(backup,backup,"",["completion"]));
                    }
                    var translator=Environment.GetEnvironmentVariable("LP_TEST_TRANSLATOR")??"";
                    if(translator!=""&&translator!=LocalTranslator){
                        if(!Access()!.Models.Contains(translator))throw new Exception("Translator not configured");
                        await ValidateWorker(target with{Model=translator},ct);
                        if(!form.profiles.Any(p=>p.Id==translator))form.profiles.Add(new(translator,translator,"",["completion"]));
                    }
                    form.agentSettings=new(new(){[AgentRole.Manager]=manager,[AgentRole.Architect]=modelId,[AgentRole.Inspector]=modelId,[AgentRole.Tester]=modelId,[AgentRole.Quality]=modelId},Translator:translator);
                    form.model.Items.Clear();form.model.Items.Add(AutoId);form.model.SelectedItem=AutoId;
                }
                string q="/exe Направи графичен калкулатор с бутони за цифри, десетична точка, събиране, изваждане, умножение, деление, изчистване и равно. Покажи грешка при деление на нула.";
                form.StartTrace(q);
                if(Environment.GetEnvironmentVariable("LP_TEST_VIEW")=="1")new RequestView(form.trace.Read,"Калкулатор · Заявки и отговори"){Icon=form.Icon}.Show();
                using var feed=new System.Windows.Forms.Timer{Interval=300};
                string? transcript=Environment.GetEnvironmentVariable("LP_TEST_TRANSCRIPT");
                if(!string.IsNullOrEmpty(transcript)){
                    feed.Tick+=(_,_)=>File.WriteAllText(transcript,form.trace.Read());
                    feed.Start();
                }
                Console.WriteLine(q);
                var plan=new WorkPlan(form,modelId,q);
                form.StartMonitor(modelId);
                Console.WriteLine("Repair models: "+string.Join(", ",plan.TeamModels));

                await plan.Begin(false,false,false,ct);
                if(plan.Brief==""||!plan.Context.Contains(plan.Brief)||File.Exists(Path.Combine(root,"stream.txt")))throw new Exception("Missing pre-code brief");
                Console.WriteLine("PLAN "+plan.BriefModel+"\n"+plan.Brief);
                if(!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("LP_TEST_TRANSLATOR"))){
                    if(plan.English.Length==0)throw new Exception("Missing translation");
                    Console.WriteLine("TRANSLATOR "+form.agentSettings.Translator+"\n"+plan.English);
                }
                if(plan.Specification==""||!plan.WriterInput(q).Contains(plan.Specification))throw new Exception("Missing design");
                Console.WriteLine("PASS expanded before generation");
                bool first=Environment.GetEnvironmentVariable("LP_TEST_FIRST_CODE")=="1";
                var output=Directory.CreateDirectory(Path.Combine(root,"output")).FullName;
                var exe=await BuildProgram(q,modelId,output,ct,line=>{Console.WriteLine(line);form.trace.Line(line);},stream:chunk=>{
                        string path=Path.Combine(root,"stream.txt");
                        File.AppendAllText(path,chunk);
                        if(first&&new FileInfo(path).Length>=300)throw new FirstCode();
                    },diagnostic:line=>{Console.WriteLine(line);form.trace.Line(line);},
                    allowTest:src=>{
                        File.WriteAllText(Path.Combine(root,"generated.txt"),src);
                        if(System.Text.RegularExpressions.Regex.IsMatch(src,@"(?i)\bProcess\s*\.|new\s+Process\b|ProcessStartInfo|DllImport|HttpClient|WebClient|System\.Net|RegistryKey|File\.Delete|Directory\.Delete|System\.Reflection|unsafe\b"))throw new Exception("Unexpected API");
                        return true;
                    },session:new TestSession(modelId,(title,text)=>{Console.WriteLine(text);return true;}){Generated=true},work:plan,decide:(_,_,_)=>throw new Exception("No manual rewrite"));
                form.trace.Line("EXE "+exe); Console.WriteLine("EXE "+exe);
                string project=Path.GetDirectoryName(exe)!;
                var report=File.ReadAllText(Path.Combine(project,"tests.txt"));Console.WriteLine(report);form.trace.Line(report);if(!report.Contains("Повторение на готовия EXE")||report.Contains("FAIL"))throw new Exception("Unverified calculator");done=true;
            }catch(FirstCode){done=true;Console.WriteLine("PASS started writer after design");}catch(Exception e){form.trace.Line(e.Message);Console.WriteLine(e);error=e;}
            finally{
                if(Environment.GetEnvironmentVariable("LP_TEST_TRANSCRIPT") is {Length:>0} log)File.WriteAllText(log,form.trace.Read());
                form.Close();
            }
        };
        Application.Run(form);if(!done||error!=null)Environment.ExitCode=1;
    }
}
