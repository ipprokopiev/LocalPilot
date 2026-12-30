using System.Text.Json.Nodes;
static class RecoveryChecks {
    [STAThread] static void Main()=>Pilot.CheckRecovery();
}
partial class Pilot {
    sealed class FakeRunner:HttpMessageHandler {
        public List<string> Calls=[];
        public int Parallel,Busy,Disconnected;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct){
            if(req.Method==HttpMethod.Get){
                Calls.Add("tags");
                return new(){Content=new StringContent("""{"models":[{"name":"second"}]}""")};
            }
            var parsed=JsonNode.Parse(await req.Content!.ReadAsStringAsync(ct))!;
            var id=parsed["model"]!.ToString();
            if(id=="reconnect"&&Interlocked.Increment(ref Disconnected)==1)throw new HttpRequestException("offline");
            if(id=="compact"){
                var list=parsed["messages"]!.AsArray();
                if(list.Count>2)return new(System.Net.HttpStatusCode.BadRequest){Content=new StringContent("context length")};
                if(list.Count!=2||list[0]!["content"]!.ToString()!="system"||list[1]!["content"]!.ToString()!="task")throw new Exception("lost task");
            }
            if(id is "left" or "right"){
                Parallel=Math.Max(Parallel,Interlocked.Increment(ref Busy));
                await Task.Delay(150,ct);Interlocked.Decrement(ref Busy);
                int line=id=="left"?2:5;
                var edit=new Edit(line,"int x = bad;","int x = 1;");
                return new(){Content=new StringContent(System.Text.Json.JsonSerializer.Serialize(new{message=new{content=System.Text.Json.JsonSerializer.Serialize(new PatchReply([edit]))},done=true}))};
            }
            if(id=="legacy"){
                if(req.RequestUri!.AbsolutePath=="/api/chat")
                    return new(System.Net.HttpStatusCode.BadRequest){Content=new StringContent("PRIVATE_DATA model does not support chat")};
                if(req.RequestUri.AbsolutePath!="/api/generate" || parsed["think"]!=null || parsed["format"]!=null ||
                   !parsed["prompt"]!.ToString().Contains("17+25") || !parsed["system"]!.ToString().Contains("C#"))
                    throw new Exception("invalid source fallback");
                Calls.Add("generate");
                return new(){Content=new StringContent("""{"response":"class Program { static void Main() { System.Console.WriteLine(17+25); } }","done":true}""")};
            }
            if(id=="badformat"&&parsed["format"] is JsonObject)return new(System.Net.HttpStatusCode.BadRequest){Content=new StringContent("PRIVATE_DATA invalid schema")};
            if(id=="badformat"&&(parsed["format"]?.ToString()!="json"||!parsed["messages"]!.ToString().Contains("required")))throw new Exception("schema lost");
            if(id=="long")return new(System.Net.HttpStatusCode.BadRequest){Content=new StringContent("PRIVATE_DATA input exceeds the context length")};
            Calls.Add(id);
            if(id=="first")return new(System.Net.HttpStatusCode.InternalServerError){Content=new StringContent("PRIVATE_DATA CUDA out of memory")};
            return new(){Content=new StringContent("""{"message":{"content":"OK"},"done":true}""")};
        }
    }
    static void AssertRecovery(bool ok,string label){
        if(!ok)throw new Exception(label);
        Console.WriteLine("PASS "+label);
    }
    static async Task ExerciseRecovery(){
        var handler=new FakeRunner();
        using var client=new HttpClient(handler){BaseAddress=api.BaseAddress};
        var original=api;api=client;
        try{
            var config=new ModelAccess("http://192.168.10.212:11434/",["allowed"],"allowed");
            LocalStore.Write(ModelFile,config);
            AssertRecovery(TestWorker(Access()).Model=="allowed"&&!Allowed(Access(),api.BaseAddress!,"allowed")&&!Allowed(config,new Uri(config.Server),"other"),"persisted model list and host isolation");
            try{await Ask("allowed",[],false,default);throw new Exception("leak");}catch(InvalidOperationException){AssertRecovery(handler.Calls.Count==0,"no local fallback");}
            try{TestWorker(config with{Server=HomeOllama});throw new Exception("local test");}catch(InvalidOperationException){AssertRecovery(true,"loopback tests forbidden");}
            File.Delete(ModelFile);
            AssertRecovery(await Ask("reconnect",[],false,default)=="OK"&&handler.Disconnected==2,"reconnect once");
            AssertRecovery(await Ask("compact",[new{role="system",content="system"},new{role="user",content="old"},new{role="assistant",content="old"},new{role="user",content="task"}],false,default)=="OK","400 retains system and current task");
            var fn=Path.Combine(root,"progress.json");
            var save=new FunctionProgress(fn);
            save.Add("class A {\nvoid X(){");save.Add("}\nvoid Y(){");
            AssertRecovery(new FunctionProgress(fn).Load()=="class A {\nvoid X(){}","resume at complete method");
            var repaired=await IndependentFixes("class A {\nint x = bad;\n}\nclass B {\nint x = bad;\n}",[new(2,"CS0103"),new(5,"CS0103")],["left","right"],"fix",Console.WriteLine,default);
            AssertRecovery(handler.Parallel==2&&repaired!=null&&!repaired.Code.Contains("bad"),"parallel edits merged");
            var dependent=await IndependentFixes("class A {\nint x = bad;\n}\nclass B : A {\nint x = bad;\n}",[new(2,"CS0103"),new(5,"CS0103")],["left","right"],"fix",Console.WriteLine,default);
            AssertRecovery(dependent==null,"dependent files stay sequential");
            var path400=await BuildProgram("/exe конзолно приложение за 17+25","legacy",root,default,Console.WriteLine,
                allowTest:_=>true,session:new TestSession("legacy",(_,_)=>true));
            AssertRecovery(handler.Calls.Count(x=>x=="generate")==1 && File.Exists(path400) &&
                File.ReadAllText(Path.Combine(Path.GetDirectoryName(path400)!,"tests.txt")).Contains("Без функционална проверка"),"400 on test plan preserves EXE without false pass");
            using(var app400=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path400){
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true})!)
                AssertRecovery(app400.WaitForExit(5000)&&app400.ExitCode==0&&app400.StandardOutput.ReadToEnd().Trim()=="42","alternate API EXE prints 42");
            var schema=JsonNode.Parse("""{"type":"object","required":["test"]}""");
            AssertRecovery(await Ask("badformat",[new{role="user",content="sample"}],false,default,null,schema)=="OK","schema rejected then JSON retry");
            try{await Ask("long",[],false,default);throw new Exception("incorrect retry");}
            catch(ServerFailure ex){AssertRecovery(ex.StatusCode==System.Net.HttpStatusCode.BadRequest&&ex.Cause=="context"&&!ex.Message.Contains("PRIVATE_DATA"),"400 context diagnosis");}
            handler.Calls.Clear();
            try{await Ask("first",[],false,default);throw new Exception("manual");}catch(ServerFailure e){AssertRecovery(e.Cause=="memory"&&handler.Calls.SequenceEqual(["first","tags"]),"manual health check without switching");}
            handler.Calls.Clear();
            using var scope=new RecoveryScope([new("first","a","4B",["completion"]),new("second","b","2B",["completion"])],Job.Code,_=>{}).Activate();
            string output="";
            var text=await Ask("first",[],false,default,x=>output+=x,new JsonObject(),true);
            AssertRecovery(text=="OK"&&output=="OK"&&handler.Calls.SequenceEqual(["first","tags","second"]),"stream switches after 500");
            AssertRecovery(await Ask("first",[],false,default)=="OK"&&handler.Calls.Count==4,"skip failed model for task");
            using var auto=new RecoveryScope([new("long","a","4B",["completion"]),new("second","b","2B",["completion"])],Job.Code,_=>{}).Activate();
            AssertRecovery(await Ask("long",[],false,default)=="OK","400 AUTO replacement");
        }finally{api=original;}
        const string code="""
        using System.Windows.Forms;
        class Demo {
            [STAThread] static void Main(){
                ApplicationConfiguration.Initialize();
                var f=new Form();
                var b=new Button{Text="+1",Left=16,Top=12};
                var t=new TextBox{Text="0",Left=16,Top=12};
                b.Click+=(s,e)=>t.Text=(int.Parse(t.Text)+1).ToString();
                f.Controls.Add(b); f.Controls.Add(t);
                Application.Run(f);
            }
        }
        """;
        var styled=DressWindow(code,"Създай брояч");
        AssertRecovery(styled!=code&&styled==DressWindow(styled,"брояч")&&DressWindow(code,"класически вид")==code,"modern styling, idempotence and classic opt-out");
        string folder=Directory.CreateDirectory(Path.Combine(root,"fixture")).FullName;
        File.WriteAllText(Path.Combine(folder,"MyApp.csproj"),SingleProject);
        var exe=Path.Combine(folder,"out","MyApp.exe");
        async Task<TestResult> RunDemo(string source){
            File.WriteAllText(Path.Combine(folder,"Program.cs"),source);
            var build=await Dot(folder,default,"publish","-c","Release","-r","win-x64","--self-contained","false","-p:PublishSingleFile=true","-o","out");
            if(build.code!=0)throw new Exception(build.log);
            return await WindowTests.Run(exe,"counter button",default,new TestSession("test",(_,_)=>false){Visual=new VisualCheck(null,null,(_,_)=>{})},"MyApp");
        }
        var result=await RunDemo(code);
        AssertRecovery(result.Failure.StartsWith("Layout: overlap"),"real overlapping controls "+result.Failure);
        var backup=new VisualBackup(root);
        var path=backup.Save(exe,code,result.Failure)!;
        var bytes=File.ReadAllBytes(exe);
        var watch=new LayoutWatch();
        string issue=result.Failure;
        AssertRecovery(!watch.Observe(issue)&&!watch.Observe(issue)&&watch.Observe(issue),"escalation at third match");
        var revised=Reflow(code)!.Fix.Code;
        AssertRecovery(Reflow(revised)==null,"no duplicate handler");
        var fixedResult=await RunDemo(DressWindow(revised,"брояч"));
        AssertRecovery(fixedResult.Passed,"recompiled layout and counter "+fixedResult.Summary);
        AssertRecovery(File.ReadAllBytes(path).SequenceEqual(bytes)&&!File.ReadAllBytes(exe).SequenceEqual(bytes),"previous executable preserved");
    }
    internal static void CheckRecovery(){
        ApplicationConfiguration.Initialize();
        root=Directory.CreateTempSubdirectory("LocalPilot-test-").FullName;
        try{
            using(var log=new Diagnostics()){
                Diagnostics.Begin(Job.Code);
                Task.Run(ExerciseRecovery).GetAwaiter().GetResult();
            }
            var report=ReadReport();
            AssertRecovery(!report.Contains("PRIVATE_DATA")&&report.Contains("availableMiB=")&&report.Contains("usedMiB=")&&report.Contains("cause=memory health=ready retry=True")&&report.Contains("xywh=")&&report.Contains("strategy=reflow"),"sanitized diagnostic report");
        }finally{Directory.Delete(root,true);}
    }
}
