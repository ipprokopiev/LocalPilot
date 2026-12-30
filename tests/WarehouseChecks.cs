using System.Diagnostics;
using System.Text;
static class WarehouseChecks{
    [STAThread] static void Main(){
        ApplicationConfiguration.Initialize();Pilot.CheckWarehouse();
    }
}
partial class Pilot{
    static partial class WindowTests {
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint GetDpiForWindow(nint h);
        public static async Task Warehouse(string path,string folder,CancellationToken ct,DataSpec spec){
            string ButtonFor(string op)=>spec.Actions.Single(a=>a.Op==op).Caption;
            var exe=Path.Combine(folder,"MyApp.exe");
            File.Copy(path,exe);
            for(int run=0;run<2;run++){
                using var p=Process.Start(new ProcessStartInfo(exe){UseShellExecute=false,WorkingDirectory=folder})!;
                try{
                    for(int i=0;i<100&&p.MainWindowHandle==0;i++){await Task.Delay(100,ct);p.Refresh();}
                    await Task.Delay(450,ct);
                    var controls=new List<nint>();
                    if(p.MainWindowHandle==0)throw new Exception("Missing GUI");
                    EnumChildWindows(p.MainWindowHandle,(h,_)=>{GetWindowThreadProcessId(h,out var pid);if(pid==p.Id&&IsWindowVisible(h))controls.Add(h);return true;},0);
                    var boxes=controls.Where(h=>ClassOf(h).Contains("EDIT")&&(Style(h,-16)&2048)==0).OrderBy(h=>{GetWindowRect(h,out var r);return (r.Top,r.Left);}).ToArray();
                    if(boxes.Length!=2)throw new Exception("Expected two fields");
                    async Task Check(string sku,string qty,string button,string expected){
                        var b=controls.Single(h=>ClassOf(h).Contains("BUTTON")&&Caption(h).Replace("&","")==ButtonFor(button switch{"Вход"=>"add","Изход"=>"subtract",_=>"read"}));
                        if(SetText(boxes[0],12,0,sku,2,900,out _)==0||SetText(boxes[1],12,0,qty,2,900,out _)==0||Send(b,0xF5,0,0,2,3500,out _)==0)throw new Exception("No response");
                        await Task.Delay(160,ct);
                        if(!controls.Except(boxes).Any(h=>Caption(h)==expected))throw new Exception("Expected "+expected+" got "+string.Join("|",controls.Select(Caption)));
                        Console.WriteLine($"PASS {button} {sku} {qty} => {expected}");
                    }
                    if(run==0){
                        await Check("PLA","10","Вход","10");await Check("PLA","3","Изход","7");
                        await Check("PLA","8","Изход","ERROR");await Check("ABS","5","Вход","5");
                    }else{
                        await Check("PLA","","Справка","7");await Check("ABS","","Справка","5");
                        await Check("PLA","-1","Вход","ERROR");await Check("PLA","","Справка","7");
                    }
                    if(run==0){
                        var handle=p.MainWindowHandle;
                        async Task Inspect(string name,int width,int height){
                            int Scale(int n)=>(int)(n*GetDpiForWindow(handle)/96);
                            if(width>0&&!SetWindowPos(handle,0,0,0,Scale(width),Scale(height),0x16))throw new Exception("Resize failed");
                            await Task.Delay(350,ct);
                            var frame=Capture(handle,controls.ToArray(),h=>{GetWindowThreadProcessId(h,out var pid);return pid==p.Id;});
                            if(frame.Error!="")throw new Exception(frame.Error);
                            File.WriteAllBytes(Path.Combine(folder,name+".png"),frame.Image??throw new Exception("Missing screenshot"));
                            Console.WriteLine("PASS geometry "+name);
                        }
                        await Inspect("warehouse",0,0);
                        await Inspect("narrow",440,910);
                        await Inspect("wide",1080,655);
                        await Check("PLA","","Справка","7");
                    }
                    if(!p.CloseMainWindow())throw new Exception("Cannot close window");
                    await p.WaitForExitAsync(ct).WaitAsync(TimeSpan.FromSeconds(6),ct);
                    if(p.ExitCode!=0)throw new Exception("Window failed to close");
                    using var db=new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder{
                        DataSource=Path.Combine(folder,spec.File),Mode=Microsoft.Data.Sqlite.SqliteOpenMode.ReadOnly,Pooling=false}.ToString());
                    db.Open();
                    using var query=db.CreateCommand();
                    query.CommandText="PRAGMA integrity_check";
                    if(query.ExecuteScalar()?.ToString()!="ok")throw new Exception("Corrupt database");
                    query.CommandText="SELECT count(*),sum(v) FROM entries";
                    using var rows=query.ExecuteReader();
                    if(!rows.Read()||rows.GetInt32(0)!=2||rows.GetInt32(1)!=12)throw new Exception("Unexpected persisted totals");
                    Console.WriteLine("PASS SQLite integrity, two keys and totals after exit");
                }finally{if(!p.HasExited){p.Kill(true);await p.WaitForExitAsync();}}
            }
        }
    }
    static partial void TraceBrief(string raw)=>Console.WriteLine("RAW PLAN "+raw);
    static partial void TraceDataChoice(string caption,string request,string response){
        Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] {caption} | prompt: {request} | response: {response}");
    }
    internal static void CheckWarehouse(){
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
                using var limit=new CancellationTokenSource(TimeSpan.FromMinutes(5));
                var ct=limit.Token;
                string modelId=target.Model;
                Console.WriteLine("LAN "+target.Label());

                routineApi.Value=lan;await ValidateWorker(target,ct);
                if(Environment.GetEnvironmentVariable("LP_TEST_PLANNER") is {Length:>0} manager){
                    if(!Access()!.Models.Contains(manager))throw new Exception("Planner not configured");
                    await ValidateWorker(target with{Model=manager},ct);
                    form.profiles=[new(manager,manager,"",["completion"]),new(modelId,modelId,"",["completion"])];
                    var translator=Environment.GetEnvironmentVariable("LP_TEST_TRANSLATOR")??"";
                    if(translator!=""){
                        if(!Access()!.Models.Contains(translator))throw new Exception("Translator not configured");
                        await ValidateWorker(target with{Model=translator},ct);
                        if(!form.profiles.Any(p=>p.Id==translator))form.profiles.Add(new(translator,translator,"",["completion"]));
                    }
                    form.agentSettings=new(new(){[AgentRole.Manager]=manager},Translator:translator);
                    form.model.Items.Clear();form.model.Items.Add(AutoId);form.model.SelectedItem=AutoId;
                }
                string q="""
                /exe /studio /data "Склад" SQLite stock.db полета=SKU,Количество
                Вход: add a positive quantity to the current stock
                Изход: subtract the requested quantity without allowing negative stock
                Справка: read the current quantity without changing it
                @test PLA|10|Вход; PLA|3|Изход => 7
                @test PLA|1|Изход => ERROR
                @test ABS|6|Вход; ABS||Справка => 6
                """;
                bool free=Environment.GetEnvironmentVariable("LP_TEST_FREE")=="1";
                if(free)q="/exe Направи модерна складова програма за Windows на български с графичен интерфейс и SQLite. Приемай и изписвай положителни цели количества по артикул, отказвай при недостиг. Покажи наличностите и ги запази след рестарт.";
                if(!free&&Environment.GetEnvironmentVariable("LP_TEST_EXPLICIT")!="1")
                    q="/exe /studio /data Направи складова програма на български. Приемай и изписвай количества по артикул, отказвай при недостиг. Покажи наличностите и ги запази след рестарт.";
                Console.WriteLine(q);
                var plan=new WorkPlan(form,modelId,q);
                form.StartMonitor(modelId);

                await plan.Begin(false,false,false,ct);
                if(plan.Brief==""||!plan.Context.Contains(plan.Brief)||File.Exists(Path.Combine(root,"stream.txt")))throw new Exception("Missing pre-code brief");
                Console.WriteLine("PLAN "+plan.BriefModel+"\n"+plan.Brief);
                if(!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("LP_TEST_TRANSLATOR"))){
                    if(plan.English.Length==0)throw new Exception("Missing translation");
                    Console.WriteLine("TRANSLATOR "+form.agentSettings.Translator+"\n"+plan.English);
                }
                Console.WriteLine("PASS expanded before generation");
                var output=Directory.CreateDirectory(Path.Combine(root,"output")).FullName;
                var exe=await BuildProgram(q,modelId,output,ct,Console.WriteLine,stream:chunk=>File.AppendAllText(Path.Combine(root,"stream.txt"),chunk),diagnostic:Console.WriteLine,
                    allowTest:src=>{
                        File.WriteAllText(Path.Combine(root,"generated.txt"),src);
                        if(System.Text.RegularExpressions.Regex.IsMatch(src,@"(?i)\bProcess\s*\.|new\s+Process\b|ProcessStartInfo|DllImport|HttpClient|WebClient|System\.Net|RegistryKey|File\.Delete|Directory\.Delete|System\.Reflection|unsafe\b"))throw new Exception("Unexpected API");
                        return true;
                    },session:new TestSession(modelId,(title,text)=>{Console.WriteLine(text);return true;}){Generated=true},work:plan,decide:(_,_,_)=>throw new Exception("No manual rewrite"));
                Console.WriteLine("EXE "+exe);
                string project=Path.GetDirectoryName(exe)!;
                if(free){Console.WriteLine(File.ReadAllText(Path.Combine(project,"tests.txt")));done=true;return;}
                if(!File.ReadAllText(Path.Combine(project,"tests.txt")).Contains("Повторение на готовия EXE"))throw new Exception("No replay");
                if(!File.Exists(Path.Combine(project,"architecture.json"))||AppSources(project).Length<2||Directory.GetFiles(project,"*.db").Length!=0)throw new Exception("Invalid delivery");
                await WindowTests.Warehouse(exe,Directory.CreateDirectory(Path.Combine(root,"acceptance")).FullName,ct,plan.Data!);
                done=true;Console.WriteLine("PASS live Ollama warehouse");
            }catch(Exception e){Console.WriteLine(e);error=e;}
            finally{form.Close();}
        };
        Application.Run(form);if(!done||error!=null)Environment.ExitCode=1;
    }
}
