using System.Text.Json;
using System.Text.Json.Nodes;

static class LearningChecks {
    [STAThread] static void Main(string[] args){
        ApplicationConfiguration.Initialize();
        Pilot.TestExperience(args[0],args[1]=="replay").GetAwaiter().GetResult();
    }
}
partial class Pilot {
    const string Initial="static int value = Missing;";
    const string Wrong="static int value = Wrong + Absent;";
    const string Resolved="static int value = 0; // PRIVATE_LESSON";
    const string CounterSource="""
    class Demo
    {
    static int value = Missing;
    [System.STAThread] static void Main(){
        ApplicationConfiguration.Initialize();
        var f = new Form { StartPosition=FormStartPosition.Manual, Location=new Point(16,60) };
        var b = new Button { Text="+1", Top=65, Left=12 };
        var output = new TextBox { ReadOnly=true, Text="0", Left=12, Top=15 };
        b.Click+=(s,e)=>output.Text=(++value).ToString();
        f.Controls.Add(b); f.Controls.Add(output);
        Application.Run(f);
    }
    }
    """;
    sealed class LessonModel(bool replay):HttpMessageHandler {
        public int Calls,Edits;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct){
            Calls++;
            if(replay)throw new Exception("Unexpected model request");
            var body=JsonNode.Parse(await req.Content!.ReadAsStringAsync(ct))!;
            string answer="check initial value";
            if(body["format"]!=null){
                var replacement=++Edits switch{1=>Wrong,2=>Resolved,_=>throw new Exception("unexpected edit")};
                answer=JsonSerializer.Serialize(new PatchReply([new Edit(3,Initial,replacement)]));
            }
            return new(){Content=new StringContent(JsonSerializer.Serialize(new{message=new{content=answer},done=true})+"\n")};
        }
    }
    internal static async Task TestExperience(string folder,bool replay){
        root=folder;
        void Require(bool ok,string label){
            if(!ok)throw new Exception(label);
            Console.WriteLine("PASS "+label);
        }
        var model=new LessonModel(replay);
        api=new HttpClient(model){BaseAddress=api.BaseAddress};
        var log=new List<string>();
        var path=await BuildProgram("counter button","test",root,default,s=>{log.Add(s);Console.WriteLine(s);},
            diagnostic:log.Add,allowTest:_=>true,session:new TestSession("test",(_,_)=>false){Visual=new VisualCheck(null,null,(_,_)=>{})},existingCode:CounterSource);
        var dir=Path.GetDirectoryName(path)!;
        Require(File.Exists(path)&&File.ReadAllText(Path.Combine(dir,"tests.txt")).Contains("25/25"),"compiled and passed 25 clicks");
        var rows=Learning.Summary();
        Require(rows.Count==2&&rows.Count(x=>x.Success&&x.Tested)==1&&rows.Count(x=>!x.Success&&x.Insert==null)==1,"one verified lesson and one regression");
        Require(!System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(Learning.Store)).Contains("PRIVATE_LESSON"),"no plaintext source");
        if(!replay){
            Require(model.Edits==2,"seeded two proposals");
            return;
        }
        Require(model.Calls==0&&log.Any(s=>s.Contains("позната поправка"))&&rows.First().Uses==2,"cross-process replay without model");
        Require(log.Any(s=>s.Contains("1/50"))&&!log.Any(s=>s.Contains("2/50")),"replay counted only after verification");
        var memory=new Learning("different goal",Console.WriteLine);
        memory.Begin(CounterSource,[new(3,"CS0103: Missing")],null);
        Require(memory.Recall()==null&&memory.Hint.Contains("declarations")&&!memory.Hint.Contains("PRIVATE"),"only abstract hints outside exact context");
        var sample=new Learning("demo",Console.WriteLine);
        Fault[] faults=[new(3,"CS0103: Missing")];
        sample.Begin(CounterSource,faults,null);
        var wrong=CounterSource.Replace(Initial,Wrong);
        sample.Record(wrong,false,false);
        var again=new Learning("demo",Console.WriteLine);
        again.Begin(CounterSource,faults,null);
        Require(again.FailedBefore(wrong)&&!again.FailedBefore(CounterSource.Replace(Initial,Resolved)),"skip known regression only");
        sample.Begin(CounterSource,faults,null);sample.Record(CounterSource.Replace(Initial,Resolved),true,false);
        Require(!Learning.Summary().First().Tested,"compiler-only fix marked separately");
        var chain=new Learning("two fixes",Console.WriteLine);
        chain.Begin(CounterSource,faults,null);
        chain.Begin(CounterSource.Replace(Initial,"static int value = old;"),faults,null);
        chain.Record(CounterSource.Replace(Initial,Resolved),true,true);
        var fromStart=new Learning("two fixes",Console.WriteLine);
        fromStart.Begin(CounterSource,faults,null);
        Require(fromStart.Recall()?.Code==CounterSource.Replace(Initial,Resolved),"verified multi-step shortcut");
        fromStart.Record(CounterSource.Replace(Initial,Resolved),false,false);
        fromStart.Begin(CounterSource,faults,null);
        Require(fromStart.Recall()==null&&fromStart.FailedBefore(CounterSource.Replace(Initial,Resolved)),"retire regressed shortcut");
        File.WriteAllText(Learning.Off,"off");
        var disabled=new Learning("demo",Console.WriteLine);
        disabled.Begin(CounterSource,faults,null);
        Require(disabled.Recall()==null&&disabled.Hint==""&&!disabled.FailedBefore(wrong),"disabled memory");
        File.Delete(Learning.Off);
        File.WriteAllText(Learning.Store,"corrupt");
        var broken=new Learning("demo",Console.WriteLine);
        broken.Begin(CounterSource,faults,null);
        Require(broken.Recall()==null&&File.ReadAllText(Learning.Store)=="corrupt","damaged memory bypassed");
        File.Delete(Learning.Store);
        Require(Learning.Summary().Count==0,"clear memory");
    }
}
