using System.Net.Http.Json;
using System.Text.Json.Nodes;

static class ResourceChecks {
    [STAThread] static void Main(){
        ApplicationConfiguration.Initialize();
        Pilot.CheckResources();
    }
}
partial class Pilot {
    static void CheckResource(bool ok,string message){
        if(!ok)throw new Exception(message);
        Console.WriteLine("PASS "+message);
    }
    sealed class CaptureChoice:HttpMessageHandler {
        public JsonNode? Body;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct){
            Body=JsonNode.Parse(await req.Content!.ReadAsStringAsync(ct));
            return new(){Content=new StringContent("""{"message":{"content":"OK"},"done":true}""")};
        }
    }
    static async Task ResourcePolicy(){
        var small=new Profile("tiny","1","2B",["completion"],Bytes:2*GiB);
        var big=new Profile("large","2","14B",["completion","vision"],Bytes:9*GiB);
        var s=new LoadInfo(97,16*GiB,6*GiB,[new("A","shared",128*MiB,0,6*GiB,25)]);
        var c=new Capacity(s,[],true);
        CheckResource(s.Budget<5*GiB&&s.Budget>4*GiB,"no double counting integrated memory");
        CheckResource(!c.FitsMemory(big)&&c.FitsMemory(small),"predict load");
        CheckResource(c.Choose(big,[small,big],Job.Code)==small,"prefer smaller model");
        CheckResource(c.Choose(big,[small,big],Job.Vision)==big,"protect vision requirements");
        CheckResource(Capacity.Empty.Choose(big,[small,big],Job.Code)==big,"no measurement keeps preference");
        var gpu=new GpuInfo("B","discrete",12*GiB,1*GiB,2*GiB,50);
        var dedicated=c with{Load=s with{Devices=[s.Devices[0],gpu]}};
        CheckResource(dedicated.FitsMemory(big)&&dedicated.Load.Primary==gpu,"dedicated VRAM budget on multiple adapters");
        CheckResource(!(c with{Load=s with{Devices=[gpu with{Used=null}]}}).FitsMemory(big),"unavailable VRAM not counted");
        var data=Capacity.Decode(JsonNode.Parse("""{"models":[{"name":"large","size":10000,"size_vram":999}]}""")!.AsObject());
        CheckResource((c with{Running=data}).Choose(big,[big,small],Job.Chat)==big&&data.Single().Video==999,"no second allocation for loaded model");
        var tight=c with{Load=s with{Free=GiB}};
        CheckResource(tight.IdleSeconds==20&&c.IdleSeconds==120&&(tight with{Load=s with{Free=100*MiB}}).IdleSeconds==0,"adaptive idle timeout");
        var capped=new JsonObject{["options"]=new JsonObject{["num_predict"]=150}};
        tight.Configure(capped,8);
        CheckResource((int)capped["options"]!["num_thread"]! ==4&&(int)capped["options"]!["num_predict"]! ==150,"CPU cap preserves other options");
        var handler=new CaptureChoice();
        var original=api;
        using var fake=new HttpClient(handler){BaseAddress=original.BaseAddress};
        api=fake;
        try{
            using(var scope=new RecoveryScope([big,small],Job.Code,Console.WriteLine,()=>tight).Activate()){
                await Ask("large",[],false,default,null,null,true);
                CheckResource(handler.Body!["model"]!.ToString()=="tiny"&&handler.Body["keep_alive"]!.ToString()=="20","actual AUTO request");
            }
            using(var scope=new RecoveryScope([],Job.Code,Console.WriteLine,()=>tight).Activate()){
                await Ask("large",[],false,default);
                CheckResource(handler.Body!["model"]!.ToString()=="large"&&handler.Body["keep_alive"]==null&&handler.Body["options"]==null,"manual remains unchanged");
            }
        }finally{api=original;}
        if(Environment.GetEnvironmentVariable("LP_TEST_PORT") is string port){
            using var http=new HttpClient{BaseAddress=new Uri("http://127.0.0.1:"+int.Parse(port)+"/"),Timeout=TimeSpan.FromMinutes(2)};
            const string model="qwen3.5:4b";
            var body=JsonNode.Parse("""{"model":"qwen3.5:4b","messages":[{"role":"user","content":"OK"}],"think":false,"stream":false,"options":{"num_predict":1}}""")!.AsObject();
            tight.Configure(body,8);
            using var call=await http.PostAsJsonAsync("api/chat",body);
            call.EnsureSuccessStatusCode();
            async Task<bool> Loaded()=>Capacity.Decode(await http.GetFromJsonAsync<JsonObject>("api/ps")).Any(p=>p.Name==model);
            CheckResource(await Loaded(),"isolated Ollama model loaded");
            for(int i=0;i<35&&await Loaded();i++)await Task.Delay(1000);
            CheckResource(!await Loaded(),"isolated Ollama model released after idle period");
        }
    }
    internal static void CheckResources(){
        root=Directory.CreateTempSubdirectory("LocalPilot-test-").FullName;
        Task.Run(ResourcePolicy).GetAwaiter().GetResult();
        using var f=new Pilot();
        Exception? error=null;
        f.Shown+=async(_,_)=>{
            try{
                await Task.Delay(4800);
                var l=f.capacity.Load;
                Console.WriteLine(f.resourceBar.Text+" "+l.Primary);
                CheckResource(l.Cpu is >=0 and <=100&&l.Total>0&&l.Free>0,"live CPU and RAM sampling");
                CheckResource(f.resourceBar.Visible&&f.usageButton.Visible&&
                    !f.resourceBar.Bounds.IntersectsWith(f.usageButton.Bounds)&&
                    f.resourceBar.Parent!.ClientRectangle.Contains(f.resourceBar.Bounds)&&f.input.Bottom>0,"separate resource and token bars");
                CheckResource(f.profiles.Any(p=>p.Bytes>0),"Ollama model sizes");
                using var timer=new System.Windows.Forms.Timer{Interval=700};
                bool shown=false;
                timer.Tick+=(_,_)=>{
                    timer.Stop();
                    var form=Application.OpenForms.Cast<Form>().FirstOrDefault(x=>x.Text=="LocalPilot · Ресурси");
                    shown=form?.Controls.OfType<ListView>().Single().Items.Count>0;
                    form?.Close();
                };
                timer.Start();f.resourceBar.PerformClick();
                CheckResource(shown,"model estimates dialog");
            }catch(Exception e){error=e;}
            finally{f.Close();}
        };
        Application.Run(f);
        if(error!=null)throw error;
    }
}
