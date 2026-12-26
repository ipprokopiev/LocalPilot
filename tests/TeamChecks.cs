using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

static class TeamChecks {
    [STAThread] static void Main(){
        ApplicationConfiguration.Initialize();Pilot.TestTeam();
    }
}
partial class Pilot {
    internal static void TestTeam(){
        root=Directory.CreateTempSubdirectory("LP-Team-").FullName;
        using var form=new Pilot();Exception? error=null;
        static void Check(bool success,string label){
            if(!success)throw new Exception(label);
            Console.WriteLine("PASS "+label);
        }
        form.Shown+=async(_,_)=>{
            try{
                await Task.Delay(2800);form.detect.Stop();form.resourceClock.Stop();
                form.ClearChat();form.save.Checked=true;form.SetAutonomy(Autonomy.Standard);
                form.history.Add(new("user","PRIVATE_HISTORY"));
                int running=0,peak=0,requests=0;
                var work=new List<(string host,string part)>();
                var sent=new List<string>();
                string mode="";
                static HttpListener Listen(){
                    using var free=new TcpListener(IPAddress.Loopback,0);
                    free.Start();int port=((IPEndPoint)free.LocalEndpoint).Port;free.Stop();
                    var l=new HttpListener();l.Prefixes.Add($"http://127.0.0.1:{port}/");l.Start();return l;
                }
                using var first=Listen();using var second=Listen();
                async Task Serve(HttpListener server,string model){
                    while(server.IsListening){
                        var c=await server.GetContextAsync();requests++;
                        var resp=c.Response;object reply=new{};
                        switch(c.Request.Url!.AbsolutePath){
                            case "/api/tags":reply=new{models=new[]{new{name=model}}};break;
                            case "/api/show":reply=new{capabilities=new[]{mode=="embed"&&model=="B"?"embedding":"completion"}};break;
                            case "/api/chat":
                                using(var r=new StreamReader(c.Request.InputStream)){
                                    var body=JsonNode.Parse(await r.ReadToEndAsync())!;
                                    string system=body["messages"]![0]!["content"]!.ToString();
                                    string data=body["messages"]![1]!["content"]!.ToString();
                                    sent.Add(data);
                                    string answer;
                                    if(body["format"]!=null)answer=mode=="badplan"?"{}":"""{"parts":["Първа част","Втора част"]}""";
                                    else if(system.StartsWith("Обедини")){
                                        if(mode=="nomerge")resp.StatusCode=503;
                                        answer="Обобщение "+model;
                                    }else{
                                        work.Add((model,data));running++;peak=Math.Max(peak,running);
                                        await Task.Delay(mode=="slow"?1200:240);running--;
                                        if(mode=="fail"&&model=="A")resp.StatusCode=503;
                                        answer=mode=="real"?"42":"Резултат "+model;
                                    }
                                    reply=new{model,done=true,prompt_eval_count=10,eval_count=4,message=new{content=answer}};
                                }break;
                            default:resp.StatusCode=404;break;
                        }
                        resp.ContentType="application/json";
                        try{resp.Close(JsonSerializer.SerializeToUtf8Bytes(reply),false);}catch(HttpListenerException){}
                    }
                }
                var services=Task.WhenAll(Serve(first,"A"),Serve(second,"B"));
                var a=new TeamNode(first.Prefixes.Single(),"A");var b=new TeamNode(second.Prefixes.Single(),"B");
                LocalStore.Write(NodeFile,new[]{a,b});
                Check(ReadNodes().SequenceEqual(new[]{a,b}),"read saved nodes");
                foreach(var invalid in new[]{a,a with{Address="https://example.org"},b with{Model="test-cloud"}}){
                    try{ValidateNodes([a,invalid]);throw new Exception("accepted invalid server");}catch(InvalidDataException){Check(true,"block invalid node");}
                }
                bool approve=false;
                using var timer=new System.Windows.Forms.Timer{Interval=120};
                timer.Tick+=(_,_)=>{
                    foreach(var dialog in form.OwnedForms.OfType<Sheet>()){
                        if(dialog.Text=="Разпределена работа"){
                            using var screen=new Bitmap(dialog.Width,dialog.Height);dialog.DrawToBitmap(screen,dialog.ClientRectangle);
                            screen.Save(Path.Combine(AppContext.BaseDirectory,"team.png"),System.Drawing.Imaging.ImageFormat.Png);
                            dialog.DialogResult=DialogResult.Cancel;continue;
                        }
                        dialog.DialogResult=approve&&dialog.Text=="Да разпределя ли задачата?"?DialogResult.OK:DialogResult.Cancel;
                    }
                };
                timer.Start();
                async Task Send(string q){
                    form.input.Text=q;await form.Run();
                    if(services.IsFaulted)await services;
                    Console.WriteLine(form.log.Text[^Math.Min(form.log.TextLength,150)..]);
                }
                await Send("/team");Check(File.Exists(Path.Combine(AppContext.BaseDirectory,"team.png")),"open settings");
                await Send("/team Анализ");Check(requests==0&&form.input.Text!=""&&form.active==null,"no traffic if declined");
                approve=true;form.SetAutonomy(Autonomy.Observe);await Send("/team Анализ");Check(requests==0,"observe");
                form.SetAutonomy(Autonomy.Standard);
                var original=api;
                await Send("/team Анализ");
                Check(peak==2&&work.Count==2&&work.Select(w=>w.host).Distinct().Count()==2,"true concurrency");
                Check(sent.Last().Contains("Резултат A")&&sent.Last().Contains("Резултат B")&&form.history.Last().content=="Обобщение A","merge all parts");
                Check(!sent.Any(s=>s.Contains("PRIVATE_HISTORY"))&&ReferenceEquals(original,api),"no history, endpoint unchanged");
                Check(form.UsageRows().Sum(r=>r.Total)==56&&form.UsageRows().Select(r=>r.TaskId).Distinct().Count()==1,"token totals");
                Check(ReadChat(form.current!).Last().Plan?.Caption=="Готово","persist progress");
                mode="fail";work.Clear();await Send("/team x\n---\ny\n---\nz");
                Check(work.Count==4&&work.Count(w=>w.part=="y")==1&&work.Count(w=>w.part=="x")==2&&form.history.Last().content=="Обобщение B","retry failed part only");
                mode="nomerge";await Send("/team x\n---\ny");
                Check(form.history.Last().content.Contains("Резултат A")&&form.history.Last().content.Contains("Резултат B"),"preserve partial results");
                mode="badplan";await Send("/team Анализ");Check(form.history.Last().Plan?.Caption=="Готово","invalid plan fallback");
                mode="embed";await Send("/team Анализ");Check(form.history.Last().content.Contains("Само един"),"exclude incompatible model");
                mode="slow";var pending=Send("/team x\n---\ny");
                for(int i=0;i<80&&running<2;i++)await Task.Delay(40);
                Check(running==2,"two active calls");await form.Run();await pending;
                Check(form.active==null&&form.history.Last().Plan?.Caption=="Спряно","stop all");
                await Task.Delay(1300);
                if(Environment.GetEnvironmentVariable("LP_TEST_MODEL") is {} modelId){
                    mode="real";work.Clear();
                    LocalStore.Write(NodeFile,new[]{new TeamNode(HomeOllama,modelId),b});
                    await Send("/team Изчисли 17 + 25 и 6 * 7. Върни двата резултата.");
                    Check(work.Count==1&&form.history.Last().Plan?.Caption=="Готово"&&form.history.Last().content.Contains("42"),"real local Ollama and second test server");
                }
                first.Stop();second.Stop();
                try{await services;}catch(HttpListenerException){}catch(ObjectDisposedException){}
            }catch(Exception e){error=e;}finally{form.Close();}
        };
        Application.Run(form);if(error!=null)throw new Exception("Team tests",error);
    }
}
