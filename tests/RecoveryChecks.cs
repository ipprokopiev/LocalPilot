using System.Text.Json.Nodes;
static class RecoveryChecks {
    [STAThread] static void Main()=>Pilot.CheckRecovery();
}
partial class Pilot {
    sealed class FakeRunner:HttpMessageHandler {
        public List<string> Calls=[];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct){
            if(req.Method==HttpMethod.Get){
                Calls.Add("tags");
                return new(){Content=new StringContent("""{"models":[{"name":"second"}]}""")};
            }
            var parsed=JsonNode.Parse(await req.Content!.ReadAsStringAsync(ct))!;
            var id=parsed["model"]!.ToString();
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
        var fixedResult=await RunDemo(revised);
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
