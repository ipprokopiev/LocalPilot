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
        int running;
        public int Peak;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct){
            var body=JsonNode.Parse(await req.Content!.ReadAsStringAsync(ct))!;
            string id=body["model"]!.ToString();
            Calls.Add(id);
            if(id is "Designer" or "Architect"){
                int count=Interlocked.Increment(ref running);
                Peak=Math.Max(Peak,count);
                try{await Task.Delay(150,ct);}finally{Interlocked.Decrement(ref running);}
            }
            string answer=id switch{
                "Manager"=>JsonSerializer.Serialize(new{items=agentGoal.Split("; ")}),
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
                "Quality"=>JsonSerializer.Serialize(new{items=new[]{"Application.Run(f)","f.Controls.Add(b)","++value"}.Select((quote,i)=>new{id=i+1,found=true,line=10-i,quote})}),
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
                await Task.Delay(4600);
                f.resourceClock.Stop();f.detect.Stop();
                var roles=Enum.GetValues<AgentRole>();
                var picks=roles.ToDictionary(x=>x,x=>x.ToString());
                f.profiles=roles.Select(r=>new Profile(r.ToString(),r.ToString(),"2B",["completion","vision"],Bytes:GiB)).ToList();
                f.model.Items.Clear(); f.model.Items.Add(AutoId);
                foreach(var id in picks.Values)f.model.Items.Add(id);
                f.model.SelectedItem="Writer";
                f.capacity=new Capacity(new LoadInfo(15,32*GiB,24*GiB,[]),[]);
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
                    reviewSettings=fields.Count==9&&fields.Count(c=>c.Items.Cast<Option>().Any(item=>item.Key==HomeOllama))==1&&
                        form.Controls.OfType<TextBox>().Any(t=>t.PlaceholderText.Contains("Име на модел"));
                    form.Close();
                };
                timer.Start();f.ShowAgents();
                Check(selectors==8&&reviewSettings,"eight role selectors and additional review server/model");
                var handler=new TeamHandler();
                api=new HttpClient(handler){BaseAddress=api.BaseAddress};
                using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(65));
                var ct=limit.Token;
                var plan=f.live=new WorkPlan(f,"Writer",agentGoal);
                await plan.Begin(false,false,false,ct);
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
            }catch(Exception e){error=e;}
            finally{f.Close();}
        };
        Application.Run(f);
        if(error!=null)throw new Exception("Team test",error);
    }
}
