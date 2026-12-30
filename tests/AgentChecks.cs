using System.Text.Json;
using System.Text.Json.Nodes;

static class AgentChecks {
    [STAThread] static void Main(){
        ApplicationConfiguration.Initialize();
        Pilot.TestAgents();
    }
}
partial class Pilot {
    const string agentGoal="create window; add button; increment field";
    sealed class TeamHandler:HttpMessageHandler {
        public readonly System.Collections.Concurrent.ConcurrentBag<string> Calls=new();
        public bool BadSpec;
        public readonly System.Collections.Concurrent.ConcurrentQueue<string> Steps=new();
        int running;
        public int Peak;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct){
            var body=JsonNode.Parse(await req.Content!.ReadAsStringAsync(ct))!;
            string id=body["model"]!.ToString();
            Calls.Add(id);
            if(id=="Translator"||id=="Writer"||body["format"]?["properties"]?["Acceptance"]!=null||body["format"]?["properties"]?["buttons"]!=null)Steps.Enqueue(id);
            if(id=="Manager"&&Steps.Contains("Translator")&&!body["messages"]!.ToString().Contains("Create a counter"))throw new Exception("Planning before translation");
            if(body["format"]?["properties"]?["buttons"]!=null&&!body["messages"]!.ToString().Contains("One click yields one"))throw new Exception("Missing brief before design");
            if(id is "Designer" or "Architect"){
                int count=Interlocked.Increment(ref running);
                Peak=Math.Max(Peak,count);
                try{await Task.Delay(150,ct);}finally{Interlocked.Decrement(ref running);}
            }
            if(id=="Writer"&&!body["messages"]!.AsArray().Any(m=>m?["content"]?.ToString().Contains("Displays one")==true))throw new Exception("Writer did not receive plan");
            string answer=id switch{
                "Translator" when body["messages"]!.AsArray().Count==1&&body["messages"]![0]!["role"]!.ToString()=="user"=>"Create a counter with a button. Each click increments the number.",
                "Manager" when body["format"]?["properties"]?["Acceptance"]!=null=>JsonSerializer.Serialize(new{Goal="Create a counter",Behavior="Increase value",Implementation="Connect the event",Acceptance=new{input="Click once",expected="One click yields one"}}),
                "Manager"=>JsonSerializer.Serialize(new{items=agentGoal.Split("; ")}),
                "Architect" when body["format"]?["properties"]?["buttons"]!=null=>BadSpec?"{}":JsonSerializer.Serialize(new{functions=new[]{new{name="Increment",action="Increase value",expected="New value"}},buttons=new[]{new{name="+1",action="Click once",expected="Displays one"}}}),
                "Architect"=>JsonSerializer.Serialize(new{items=Enumerable.Range(1,3).Select(i=>new{id=i,component="DemoForm",test="check value"})}),
                "Designer" or "Researcher"=>"""{"advice":"Useful hint"}""",
                "Writer"=>"""
                class Demo
                {
                    static int value = Missing;
                    [System.STAThread] static void Main(){
                        var f=new System.Windows.Forms.Form{StartPosition=System.Windows.Forms.FormStartPosition.CenterScreen};
                        var b=new System.Windows.Forms.Button{Text="Add",Left=12,Top=12};
                        var t=new System.Windows.Forms.TextBox{ReadOnly=true,Text="0",Left=12,Top=62};
                        b.Click+=(s,e)=>t.Text=(++value).ToString();
                        f.Controls.Add(b); f.Controls.Add(t);
                        System.Windows.Forms.Application.Run(f);
                    }
                }
                """,
                "Inspector"=>JsonSerializer.Serialize(new PatchReply([new Edit(3,"    static int value = Missing;","    static int value = 0;")])),
                "Tester"=>"""{"cases":[{"steps":[{"action":"click","id":1,"value":""}],"target":2,"match":"equals","expected":"1"}]}""",
                "Quality"=>JsonSerializer.Serialize(new{items=new[]{"Application.Run(","f.Controls.Add(b)","++value"}.Select((quote,i)=>new{id=i+1,found=true,line=10-i,quote})}),
                _=>throw new Exception(id)
            };
            return new(){Content=new StringContent(JsonSerializer.Serialize(new{message=new{content=answer},done=true})+"\n")};
        }
    }
    internal static void TestAgents(){
        root=Directory.CreateTempSubdirectory("LocalPilot-test-").FullName;
        using var f=new Pilot();
        Exception? error=null;
        static void Check(bool ok,string text){
            if(!ok)throw new Exception(text);
            Console.WriteLine("PASS "+text);
        }
        f.Shown+=async(_,_)=>{
            try{
                const string uiExample="class ScreenA : Form {\n void Wire(){ runButton.Text = \"Go\"; }\n}";
                var field=MissingFields.Find(uiExample,[new(2,"CS0103: The name 'runButton' does not exist in the current context")])!;
                Check(field.InferControls(uiExample)!.Code.Contains("System.Windows.Forms.Button runButton = new();"),"infer control by compiler evidence and real members");
                Check(field.Apply(uiExample,"""{"runButton":"Button"}""").Code.Contains("System.Windows.Forms.Button runButton = new();"),"validated WinForms type");
                Check(InferredFix(uiExample,"CSC : error CS5001: Missing entry point")!.Code.Contains("Run(new ScreenA())"),"single window entry point");
                Check(InferredFix(uiExample+"\nclass Other : Form {}","CSC : error CS5001: Missing entry point")==null,"avoid ambiguous entry point");
                const string example="class Sample {\n void Wire(){ input.Text = \"\"; }\n void Reset(){ input.Text = \"0\"; }\n}";
                var missing=MissingFields.Find(example,[new(2,"CS0103: The name 'input' does not exist in the current context"),new(3,"CS0103: The name 'input' does not exist in the current context")])!;
                Check(missing.Names.SequenceEqual(new[]{"input"})&&missing.Context.Contains("0"),"group undeclared fields across methods");
                var corrected=missing.Apply(example,"""{"input":"private System.Windows.Forms.TextBox input = new();"}""");
                Check(corrected.Code.Contains("TextBox input")&&corrected.Code.EndsWith(example[example.IndexOf('\n')..])&&SyntaxErrors(corrected.Code)==0,"insert missing field without changing methods");
                foreach(string invalid in new[]{"private int other = 1;","private int input = 1; void Run(){}","private object input = null;","private int input = Get();"}){
                    bool denied=false;
                    try{missing.Apply(example,JsonSerializer.Serialize(new{input=invalid}));}catch(InvalidDataException){denied=true;}
                    Check(denied,"reject unrelated or unsafe member");
                }
                await Task.Delay(4600);
                f.resourceClock.Stop();f.detect.Stop();
                var roles=Enum.GetValues<AgentRole>();
                var picks=roles.ToDictionary(x=>x,x=>x.ToString());
                f.profiles=roles.Select(r=>new Profile(r.ToString(),r.ToString(),"2B",["completion","vision"],Bytes:GiB)).ToList();
                f.model.Items.Clear(); f.model.Items.Add(AutoId);
                foreach(var id in picks.Values)f.model.Items.Add(id);
                f.model.SelectedItem="Writer";
                f.capacity=new Capacity(new LoadInfo(15,32*GiB,24*GiB,[]),[]);
                f.SaveAgents(new TeamConfig(picks,RepairOnly:true)); f.agentSettings=new(new());f.LoadAgents();
                Check(f.agentSettings.RepairOnly&&f.RepairOnlyId==null,"manual choice overrides repair-only");
                f.model.SelectedItem=AutoId;
                Check(f.RepairOnlyId=="Inspector"&&f.ResolveAgent(AgentRole.Inspector,"Writer")=="Inspector","saved dedicated inspector");
                Check(!f.ContinuationModels("Writer").Contains("Inspector")&&Enum.GetValues<Job>().All(j=>f.Pick(j)!="Inspector"),"exclude dedicated inspector from ordinary assignments");
                Check(roles.Where(r=>r!=AgentRole.Inspector).All(r=>f.ResolveAgent(r,"Writer")!="Inspector"),"dedicated inspector excluded from planning, writing and testing");
                f.model.SelectedItem="Writer";
                f.SaveAgents(new TeamConfig(picks)); f.agentSettings=new(new());f.LoadAgents();
                Check(roles.All(r=>f.ResolveAgent(r,"Writer")=="Writer"),"manual");
                f.model.SelectedItem=AutoId;
                Check(roles.All(r=>f.ResolveAgent(r,"Manager")==picks[r]),"saved roles");
                Check(!ParallelAgents(new Capacity(new LoadInfo(95,32*GiB,24*GiB,[]),[]),f.profiles[1],f.profiles[2])
                    &&!ParallelAgents(f.capacity,f.profiles[1],f.profiles[1]),"CPU and same model serialize");
                using var timer=new System.Windows.Forms.Timer{Interval=400};
                int selectors=0;bool reviewSettings=false;
                timer.Tick+=(_,_)=>{
                    var form=Application.OpenForms.Cast<Form>().FirstOrDefault(x=>x.Text=="LocalPilot · Екип от AI агенти");
                    if(form==null)return;
                    timer.Stop();
                    var fields=form.Controls.OfType<ComboBox>().ToList();
                    selectors=fields.Count(c=>c.Items.Cast<Option>().Any(item=>item.Key=="Writer"));
                    reviewSettings=fields.Count==10&&fields.Count(c=>c.Items.Cast<Option>().Any(item=>item.Key==HomeOllama))==1&&
                        form.Controls.OfType<TextBox>().Any(t=>t.PlaceholderText.Contains("Име на модел"));
                    form.Close();
                };
                timer.Start();f.ShowAgents();
                Check(selectors==9&&reviewSettings,"translator and eight role selectors and additional review server/model");
                f.agentSettings=f.agentSettings with{RepairOnly=true};
                var handler=new TeamHandler();
                api=new HttpClient(handler){BaseAddress=api.BaseAddress};
                using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(65));
                var ct=limit.Token;
                var plan=f.live=new WorkPlan(f,"Writer",agentGoal);
                await plan.Begin(false,false,false,ct);
                Check(plan.BriefModel=="Manager"&&plan.Context.Contains(plan.Brief)&&plan.Brief.Contains("One click yields one")&&!handler.Calls.Contains("Writer"),"brief before writer");
                Check(WorkPlan.ReadBrief("{}")==""&&WorkPlan.ReadBrief("""{"Goal":"Create a counter","Behavior":"Create a counter","Implementation":"Create a counter","Acceptance":{"input":"click","expected":"one"}}""")=="","reject incomplete and repeated brief");
                Check(WorkPlan.ReadDesign("""{"functions":[{"name":"Increment","action":"Increase value","expected":"New value"}],"buttons":[]}""",true)=="","reject missing buttons");
                Check(handler.Steps.SequenceEqual(new[]{"Manager","Architect"}),"English bypass and order");
                Check(plan.TeamModels.First()=="Inspector"&&!handler.Calls.Contains("Inspector"),"inspector idle before first failure");
                Check(WorkPlan.NamedButtons("Add buttons for save, open, and close.").Length==3,"explicit button list");
                Check(WorkPlan.ReadDesign("""{"functions":[{"name":"Edit","action":"Change text","expected":"Updated"}],"buttons":{"open":{"name":"Open","action":"Click open","expected":"Opened"}}}""",true,"open","save")=="","reject partial list");
                Check(handler.Peak==2,"parallel planning");
                Check(plan.Context.Contains("DemoForm")&&plan.Context.Contains("Useful hint"),"merged context");
                for(int i=0;i<2;i++)Check((await plan.Research("Reference",ct)).Contains("Useful hint"),"advisory");
                Check(handler.Calls.Count(x=>x=="Researcher")==1,"reference cache");
                var session=new TestSession(plan.Tester,(_,_)=>true){Generated=true};
                var exe=await BuildProgram(agentGoal,"Writer",root,ct,Console.WriteLine,diagnostic:Console.WriteLine,session:session,allowTest:_=>true,work:plan,decide:(_,_,_)=>throw new Exception("unexpected rewrite"));
                Check(File.Exists(exe)&&handler.Calls.Count(x=>x=="Inspector")==1,"compiled with one repair");
                Console.WriteLine(string.Join(",",handler.Calls));
                Check(picks.Values.All(handler.Calls.Contains),"eight roles");
                plan.Finish("Готово");
                Check(plan.Final!.Rows.Any(r=>r.Id=="test"&&r.State=="ok"),"functional test passed");
                Check(plan.Final.Rows.Count(r=>r.Id.StartsWith("g")&&r.State=="ok")==3,"verified three requirements");
                f.agentSettings=new(picks,false);handler.Peak=0;
                await new WorkPlan(f,"Writer",agentGoal).Begin(false,false,false,ct);
                Check(handler.Peak==1,"serialized by preference");
                var (masked,restore)=WorkPlan.Protect("Добави „Изпиши“ 12,5 и 20% в Test.cs");
                Check(restore(masked.Replace("Добави","Add").Replace(" и "," and ").Replace(" в "," in "))=="Add „Изпиши“ 12,5 and 20% in Test.cs","restore literals");
                bool rejected=false;
                try{restore("Changed values");}catch(InvalidDataException){rejected=true;}
                Check(rejected,"reject changed literals");
                f.profiles.Add(new("Translator","translator","4B",["completion"]));
                f.agentSettings=f.agentSettings with{Translator="Translator"};
                var translated=new WorkPlan(f,"Writer","Направи брояч");
                await translated.Begin(false,false,false,ct);
                Check(translated.WriterInput("Направи брояч").Contains("Create a counter")&&!translated.English.Contains("Направи")&&translated.Brief.Contains("Create a counter")&&translated.English.Contains("Displays one"),"English instructions and design");
                Check(handler.Steps.TakeLast(3).SequenceEqual(new[]{"Translator","Manager","Architect"}),"translate then plan then design");
                handler.BadSpec=true;
                var blocked=new WorkPlan(f,"Writer","Направи брояч");
                bool stopped=false;
                try{await blocked.Begin(false,false,false,ct);}catch(InvalidDataException){stopped=true;}
                Check(stopped&&blocked.English==""&&handler.Steps.TakeLast(4).SequenceEqual(new[]{"Translator","Manager","Architect","Architect"}),"stop before writer after two bad designs");
            }catch(Exception e){error=e;}
            finally{f.Close();}
        };
        Application.Run(f);
        if(error!=null)throw new Exception("Team test",error);
    }
}
