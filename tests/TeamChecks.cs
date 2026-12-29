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
                                    if(mode=="code"){
                                        if(body["format"]?["properties"]?["methods"]!=null)
                                            answer="""{"methods":["int Add(int x, int y)"]}""";
                                        else if(body["format"]==null&&body["stream"]?.GetValue<bool>()==true){
                                            work.Add((model,data));running++;peak=Math.Max(peak,running);
                                            await Task.Delay(300);running--;
                                            answer=model=="A"?"class Program { static void Main(){ System.Console.WriteLine(AppLogic.Add(17,25)); } }":
                                                "public static class AppLogic { public static int Add(int x,int y)=>x+y; }";
                                        }else answer="""{"items":[{"id":1,"found":true,"line":1,"quote":"AppLogic.Add(17,25)"}]}""";
                                    }else if(mode=="docs"){
                                        running++;peak=Math.Max(peak,running);await Task.Delay(250);running--;
                                        answer=model=="A"?"""{"errors":[]}""":"""{"missing":[]}""";
                                    }else if(body["format"]!=null)answer=mode=="badplan"?"{}":"""{"parts":["Първа част","Втора част"]}""";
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
                        dialog.DialogResult=approve&&dialog.Text is "Да разпределя ли задачата?" or "Да пишат ли двата модела?"?DialogResult.OK:DialogResult.Cancel;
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
                const string multi="1. Какво е PLA?\n2. Какво е PETG?";
                form.model.Items.Clear();form.model.Items.Add(AutoId);form.model.SelectedItem=AutoId;
                Check(!form.UseParallelChat(multi,Job.Chat),"opt in only");
                LocalStore.Write(ParallelFile,true);
                form.model.Items.Add("manual");form.model.SelectedItem="manual";
                Check(!form.UseParallelChat(multi,Job.Chat),"manual model stays manual");
                form.model.SelectedItem=AutoId;
                Check(form.UseParallelChat(multi,Job.Chat)&&!form.UseParallelChat("Един въпрос?",Job.Chat)&&
                    !form.UseParallelChat("1. Избери модел\n2. После обясни избора",Job.Chat),"independent AUTO tasks only");
                LocalStore.Write(NodeFile,new[]{new TeamNode("192.168.11.20","LAN"),a,b});
                Check(form.AutoPool()[0]==a&&form.AutoPool()[1].Model=="LAN","local and LAN first without network");
                LocalStore.Write(NodeFile,new[]{a,b});
                peak=0;work.Clear();sent.Clear();
                int before=requests;approve=false;await Send(multi);
                Check(requests==before&&form.input.Text==multi,"auto decline preserves draft");
                approve=true;await Send(multi);
                Check(peak==2&&sent.Count==2&&work.Count==2&&sent.Contains("Какво е PLA?")&&sent.Contains("Какво е PETG?"),"two parallel calls without planner or merge");
                Check(form.history.Last().content.IndexOf("PLA")<form.history.Last().content.IndexOf("PETG"),"ordered results");
                mode="docs";peak=0;sent.Clear();
                using(var local=TeamHttp(a.Address)){
                    routineApi.Value=local;
                    try{
                        Check(form.ParallelReviewer()==b,"select other endpoint");
                        var remote=form.ParallelCoverage(b,".docx","Данни за проверка","A",default);
                        var proof=Proofread("A","Тестов документ","Документ",default);
                        await Task.WhenAll(remote,proof);
                        Check(peak==2&&sent.Count==2&&sent.Contains("Тестов документ")&&sent.Contains("Данни за проверка"),"parallel document review and proofread");
                    }finally{routineApi.Value=null;}
                }
                mode="code";peak=0;work.Clear();sent.Clear();
                using(var local=TeamHttp(a.Address)){
                    routineApi.Value=local;
                    try{
                        const string goal="/exe направи конзолно приложение за сбор на 17 и 25";
                        var plan=new WorkPlan(form,"A",goal);
                        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(90));
                        approve=false;
                        int old=requests;
                        Check(await plan.WritePair(goal,Console.WriteLine,null,timeout.Token)==null&&requests==old,"no code transfer without approval");
                        approve=true;
                        form.StartMonitor("A");
                        var exe=await BuildProgram(goal,"A",root,timeout.Token,s=>form.SetStage(s,s.StartsWith("Пиша")),form.StreamPart,work:plan,decide:(_,_,_)=>throw new Exception("unexpected rewrite"));
                        form.EndMonitor("Готово");
                        Check(form.versions.Count==3&&form.versions[0].ToString().Contains("class AppLogic")&&
                            form.versions[1].ToString().Contains("class Program")&&form.versions[2].ToString().Contains("class AppLogic")&&
                            form.versions[2].ToString().Contains("class Program"),"separate live source views and merged code");
                        Console.WriteLine($"Paired {plan.PairedCode}, writers {work.Count}, peak {peak}");
                        Check(plan.PairedCode&&work.Count==2&&peak==2&&work.Select(w=>w.host).Distinct().Count()==2,"simultaneous C# writers");
                        Check(!sent.Any(s=>s.Contains("PRIVATE_HISTORY"))&&work.All(w=>w.part.Contains("int Add(int x, int y)")),"same API, no history");
                        Check(AppSources(Path.GetDirectoryName(exe)!).Length==2&&File.Exists(exe),"published two source files and EXE");
                        using var process=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true})!;
                        await process.WaitForExitAsync(timeout.Token);
                        Check(process.ExitCode==0&&process.StandardOutput.ReadToEnd().Trim()=="42","compiled EXE returns 42");
                        try{PairCode("class Program { static void Main(){} }","static class AppLogic{}",["int Add(int x,int y)"]);throw new Exception("unconnected");}
                        catch(InvalidDataException){Check(true,"block disconnected code");}
                    }finally{routineApi.Value=null;}
                }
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
                if(Environment.GetEnvironmentVariable("LP_TEST_CODE_MODEL") is {} coder){
                    mode="code";work.Clear();
                    LocalStore.Write(NodeFile,new[]{a,new TeamNode(HomeOllama,coder)});
                    using var local=TeamHttp(a.Address);
                    routineApi.Value=local;
                    try{
                        const string q="/exe конзолно приложение. Реализирай Add за сбор на две цели числа и изведи сумата на 17 и 25.";
                        var plan=new WorkPlan(form,"A",q);
                        using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(5));
                        var source=await plan.WritePair(q,Console.WriteLine,null,timeout.Token);
                        Check(source!=null&&plan.PairedCode,"real Ollama logic and simulated front end");
                        var dir=Directory.CreateDirectory(Path.Combine(root,"live")).FullName;
                        File.WriteAllText(Path.Combine(dir,"MyApp.csproj"),ConsoleProject);
                        File.WriteAllText(Path.Combine(dir,"NuGet.Config"),"<configuration><packageSources><clear /></packageSources></configuration>");
                        foreach(var file in Modules(source!,true))File.WriteAllText(Path.Combine(dir,file.Key),file.Value);
                        var build=await Dot(dir,timeout.Token,"build","MyApp.csproj","-c","Release");
                        Check(build.code==0,"live pair compiles");
                    }finally{routineApi.Value=null;}
                }
                if(Environment.GetEnvironmentVariable("LP_TEST_MODEL") is {} modelId){
                    mode="real";work.Clear();
                    LocalStore.Write(NodeFile,new[]{new TeamNode(HomeOllama,modelId),b});
                    await Send("1. Колко е 17 + 25?\n2. Колко е 6 * 7?");
                    Check(work.Count==1&&work[0].part=="Колко е 6 * 7?"&&form.history.Last().Plan?.Caption=="Готово"&&form.history.Last().content.Split("2. Колко")[0].Contains("42"),"real local Ollama and second test server");
                }
                first.Stop();second.Stop();
                try{await services;}catch(HttpListenerException){}catch(ObjectDisposedException){}
            }catch(Exception e){error=e;}finally{form.Close();}
        };
        Application.Run(form);if(error!=null)throw new Exception("Team tests",error);
    }
}
