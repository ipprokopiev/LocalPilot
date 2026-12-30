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
                int running=0,peak=0,requests=0,warmed=0,rejections=0;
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
                            case "/api/tags":reply=new{models=new[]{new{name=model,size=1048576}}};break;
                            case "/api/ps":reply=new{models=Array.Empty<object>()};break;
                            case "/api/generate":warmed++;reply=new{done=true};break;
                            case "/api/show":reply=new{capabilities=new[]{mode=="embed"&&model=="B"?"embedding":"completion"}};break;
                            case "/api/chat":
                                using(var r=new StreamReader(c.Request.InputStream)){
                                    var body=JsonNode.Parse(await r.ReadToEndAsync())!;
                                    string system=body["messages"]![0]!["content"]!.ToString();
                                    string data=body["messages"]![1]!["content"]!.ToString();
                                    sent.Add(data);
                                    string answer;
                                    if(mode=="eight"&&body["think"]!=null&&body["format"]==null){
                                        rejections++;
                                        resp.StatusCode=400;reply=new{error="model does not support thinking"};break;
                                    }
                                    if(mode=="studio"){
                                        if(system.Contains("practical exam"))answer=JsonSerializer.Serialize(new{formula="a>b?a-b:0",repair="a*b",owner="Rate.cs",client="Rate.Cost(3,5)",boundary="10",expected=1});
                                        else if(body["format"]!=null)answer=JsonSerializer.Serialize(new Blueprint("none",[
                                            new("Left","public static int Get()",[]),new("Right","public static int Get()",[]),new("Program","static void Main()",["Left","Right"])]));
                                        else{
                                            running++;peak=Math.Max(peak,running);await Task.Delay(180);running--;
                                            answer=system.Contains("type Left.")?"public class Left { public static int Get()=>1; }":
                                                system.Contains("type Right.")?"public class Right { public static int Get()=>2; }":
                                                "class Program { static void Main()=>System.Console.WriteLine(Left.Get()+Right.Get()); }";
                                        }
                                    }else if(mode=="eight"){
                                        if(body["format"]?["properties"]?["methods"]!=null)
                                            answer=JsonSerializer.Serialize(new{methods=Enumerable.Range(1,7).Select(i=>$"int F{i}(int n)")});
                                        else if(body["format"]==null){
                                            running++;peak=Math.Max(peak,running);await Task.Delay(350);running--;
                                            string code;
                                            if(system.Contains("ONLY these signatures")){
                                                int i=int.Parse(System.Text.RegularExpressions.Regex.Match(system,@"int F(\d)\(").Groups[1].Value);
                                                code=$"public static class AppLogic {{ public static int F{i}(int n)=>n+{i}; }}";
                                            }else code="class Program { static void Main(){ System.Console.WriteLine("+string.Join("+",Enumerable.Range(1,7).Select(i=>$"AppLogic.F{i}(2)"))+"); } }";
                                            answer=code;
                                        }else answer="""{"items":[{"id":1,"found":true,"line":1,"quote":"AppLogic.F1(2)"}]}""";
                                    }else if(mode=="edit"){
                                        running++;peak=Math.Max(peak,running);await Task.Delay(150);running--;
                                        var choice=body["format"]!["properties"]!["edits"]!["items"]!["properties"]!["source"]!["enum"]![0]!.ToString();
                                        answer=JsonSerializer.Serialize(new{edits=new[]{new{source=choice,replacement=choice.Split('|')[1].Replace("12","34")}}});
                                    }else if(mode=="bench")answer="42";
                                    else if(mode=="code"){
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
                        dialog.DialogResult=approve&&dialog.Text is "Да разпределя ли задачата?" or "Да пишат ли двата модела?" or "Да разпределя ли програмирането?" or "Да разпределя ли редакцията?" or "Да включа ли екипа?"?DialogResult.OK:DialogResult.Cancel;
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
                var load=new LoadInfo(31,32*GiB,21*GiB,[new("x","Test",8*GiB,3*GiB,0,45)]);
                using(var stop=new CancellationTokenSource()){
                    using var listener=new TcpListener(IPAddress.Loopback,0);
                    listener.Start();
                    var loop=SendMeters(listener,IPAddress.Loopback,()=>load,stop.Token);
                    var sample=await FetchMeter(IPAddress.Loopback,((IPEndPoint)listener.LocalEndpoint).Port,stop.Token);
                    Check(sample.Cpu==31&&sample.Free==21*GiB&&sample.Primary?.Busy==45&&sample.Primary.Free==5*GiB,"agent CPU RAM GPU VRAM");
                    stop.Cancel();try{await loop;}catch(OperationCanceledException){}
                }
                using(var stop=new CancellationTokenSource()){
                    using var listener=new TcpListener(IPAddress.Loopback,0);
                    listener.Start();
                    var loop=SendMeters(listener,IPAddress.Parse("192.168.10.11"),()=>load,stop.Token);
                    try{await FetchMeter(IPAddress.Loopback,((IPEndPoint)listener.LocalEndpoint).Port,stop.Token);throw new Exception("accepted unauthorized client");}
                    catch(IOException){}catch(InvalidDataException){}
                    stop.Cancel();try{await loop;}catch(OperationCanceledException){}
                    Check(true,"agent rejects different IP");
                }
                mode="bench";sent.Clear();
                LocalStore.Write(PoolFile,new PoolOptions(false,true,true));form.nextBench=0;
                await form.AutoBenchmark();
                Check(sent.Count==2&&sent.All(x=>x=="17 + 25")&&PoolRead<Sample>(SampleFile).Count(x=>x.Kind=="Тест"&&x.Ok)==2,"daily benchmark both models");
                form.nextBench=0;await form.AutoBenchmark();
                Check(sent.Count==2,"no repeated benchmark");
                LocalStore.Write(PoolFile,new PoolOptions(false,true,false));
                form.capacity=new(load,[]);
                await form.WarmOthers([a,b],a,default);
                Check(warmed==1,"preload only idle partner");
                form.capacity=new(load with{Free=512*MiB},[]);
                await form.WarmNode(b,default);Check(warmed==1,"skip warm on memory pressure");
                form.capacity=new(load,[]);
                var synthetic=new Sample("","Тест",1000,10,true,DateTimeOffset.UtcNow);
                Check(NodeScore([synthetic],load)>NodeScore([synthetic],load with{Cpu=97}),"load weighting");
                Check(NodeScore([synthetic],load)>NodeScore([synthetic with{Ok=false}],load),"benchmark quality weighting");
                int fast=0,slow=0;
                var seq=await form.PoolJobs([a,b],Enumerable.Repeat(1,10).ToArray(),async(i,n,r)=>{
                    if(n==a)fast++;else slow++;
                    await Task.Delay(n==a?15:120);return i.ToString();
                },default,false);
                Check(fast>slow&&slow>0&&seq[9]=="9","faster model drains queue and order retained");
                int[] hits=new int[4];
                var retry=await form.PoolJobs([a,b],[1,1,1,1],async(i,n,r)=>{
                    await Task.Delay(20);hits[i]++;if(n==a)throw new IOException();return i.ToString();
                },default,false);
                Check(retry.Length==4&&hits.Sum()==5&&PoolRead<BatchStat>(BatchFile).Last().Transfers==1,"retain successful parts after disconnect");
                mode="edit";sent.Clear();peak=0;
                var editFiles=Enumerable.Range(1,2).Select(i=>new SourceFile(Path.Combine(root,"Part"+i+".cs"),"Part"+i+".cs","int value = 12;",Encoding.UTF8,["int value = 12;"])).ToArray();
                var lines=editFiles.Select(f=>new VisibleLine(f,1)).ToList();
                var edits=await form.DistributedEdit("Замени 12 с 34",lines,default);
                Check(peak==2&&edits?.Count==2&&edits.All(c=>c.Fix.Code.Contains("34")&&!File.Exists(c.File.PathName)),"isolated parallel diffs before commit");
                Check(sent.All(s=>s.Contains("Part1.cs")!=s.Contains("Part2.cs")&&!s.Contains("PRIVATE_HISTORY")),"each editor receives its own excerpt");
                form.ShowPool();await Task.Delay(250);
                Check(form.poolBoard!.Controls.OfType<ListView>().Single().Items.Count==2,"live board");
                using(var bitmap=new Bitmap(form.poolBoard.Width,form.poolBoard.Height)){
                    form.poolBoard.DrawToBitmap(bitmap,form.poolBoard.ClientRectangle);
                    bitmap.Save(Path.Combine(AppContext.BaseDirectory,"pool.png"),System.Drawing.Imaging.ImageFormat.Png);
                }
                form.poolBoard.Close();
                mode="studio";
                var helper=new UnitSpec("Ledger","Add",[]);
                const string combined="class Ledger { } record Item(int Id);";
                CheckPiece(helper,combined,["Program"]);
                var standalone=SeparateReply(combined+" class Program { static void Main(){} }",WithEntry(new Blueprint("none",[helper]),"console"),helper);
                Check(standalone.Count==2&&!standalone["Ledger"].Contains("Main")&&standalone["Program"].Contains("Main"),"recover full reply from a module request");
                CheckPiece(helper,WithoutNamespace("namespace Demo { using System; class Ledger{} }"));
                Check(WithoutNamespace("namespace Demo; class Ledger{}").Trim()=="class Ledger{}","normalize file scoped and block namespaces");
                Check(WithEntry(new Blueprint("json",[new("Core","save",["System.IO","data.json"])]),"console").units.First().needs.Length==0,"separate external dependency names from job graph");
                Check(Modules(JoinModules([combined,"class Program{ static void Main(){} }"]),true).Count==3,"split auxiliary types automatically");
                try{CheckPiece(helper,combined,["Item"]);throw new Exception("accepted duplicate ownership");}catch(InvalidDataException){Check(true,"block helper conflicts");}
                var assigned=WithEntry(new Blueprint("none",[new("Core","int Run()",[])]),"console");
                Check(Layers(assigned).Last().Single().name=="Program"&&assigned.units.Last().needs.SequenceEqual(new[]{"Core"}),"schedule missing entry point");
                Check(StudioGoal("/exe /studio приложение")&&WantsExe("/exe /studio приложение")&&!StudioGoal("/exe application"),"studio chat route");
                Check(ExamScores(new("a>b?a-b:0","a*b","Rate.cs","Rate.Cost(3,5)",10,1)).All(x=>x.Value),"practical exam five skills");
                Check(!FormulaOk("a+b",(x,y)=>x*y)&&!FormulaOk("System.IO.File.ReadAllText(path)",(x,y)=>0),"reject bad solution and unsafe expressions");
                Check(!(await form.RunExam(a,default)).Contains("×"),"exam through endpoint including numeric strings");
                LocalStore.Write(PoolFile,new PoolOptions(AutoExam:true));form.nextBench=0;
                await form.AutoBenchmark();
                Check(PoolRead<Sample>(SampleFile).Count(s=>s.Kind=="Практически изпит")==2,"only untested models take weekly exam");
                LocalStore.Write(PoolFile,new PoolOptions());
                GradeNode(b,"Поправки",false,50);
                Check(Specialists([b,a],"Поправки")[0]==a,"role selection from history");
                try{Layers(new("none",[new("Program","call X",["X"]),new("X","call Program",["Program"])]));throw new Exception("accepted cycle");}
                catch(InvalidDataException){Check(true,"block cyclic dependencies");}
                using(var apiForStudio=TeamHttp(a.Address)){
                    routineApi.Value=apiForStudio;
                    const string job="/exe /studio конзолно приложение";
                    form.book=new ProjectLog{Generated=true,Goal=job};
                    sent.Clear();peak=0;
                    var firstPlan=new WorkPlan(form,"A",job);
                    var program=await firstPlan.Studio(job,Console.WriteLine,null,default);
                    Check(peak==2&&sent.Count==4&&sent.Last().Contains("class Left")&&sent.Last().Contains("class Right"),"two parallel modules before dependent entry");
                    Check(firstPlan.Examiner!=null&&firstPlan.Examiner!=Specialists([a,b],"Логика")[0],"independent tester");
                    Check(firstPlan.FeedNames().Length==3&&firstPlan.Feed("Program").Contains("class Program"),"per-module live code");
                    var checkpoint=StudioPath(form.book.Id,job);
                    var snapshot=JsonSerializer.Deserialize<Milestone>(File.ReadAllText(checkpoint))!;
                    Check(firstPlan.Auditor!=null&&HostKey(firstPlan.Auditor)!=snapshot.Files["Program"].Author,"different model reviews entry");
                    snapshot.Files.Remove("Program");LocalStore.Write(checkpoint,snapshot);
                    sent.Clear();form.resuming=true;
                    form.book=JsonSerializer.Deserialize<ProjectLog>(JsonSerializer.Serialize(form.book));
                    form.live=new WorkPlan(form,"A",job);
                    var restored=await form.live.Studio(job,Console.WriteLine,null,default);
                    Check(restored==program&&sent.Count==1,"restore from disk and generate only missing file");
                    form.OpenStudioBoard();
                    Check(form.studioBoard!.Controls.OfType<ListView>().Single().Items.Count>=4,"studio board");
                    Check(form.studioBoard.Controls.OfType<ComboBox>().Single().Items.Contains("Program"),"module picker");
                    form.studioBoard.Close();
                    var links=InspectSources(Modules(restored,true).Select(x=>(x.Key,x.Value)),default);
                    Check(links.Length==3&&RelatedFiles(links,"Left").Contains("Program.cs"),"cross file index");
                    Check(RootContext(restored,[new Fault(Array.FindIndex(LinesOf(restored),line=>line.Contains("class Program"))+1,"bug")]).Contains("Get"),"repair dependency context");
                    form.resuming=false;form.book=null;form.live=null;routineApi.Value=null;
                }
                var extra=Enumerable.Range(0,6).Select(_=>Listen()).ToArray();
                var servers=extra.Select((l,i)=>Serve(l,"extra"+i)).ToArray();
                try{
                    mode="eight";peak=0;
                    var fleet=new[]{a,b}.Concat(extra.Select((l,i)=>new TeamNode(l.Prefixes.Single(),"extra"+i))).ToArray();
                    LocalStore.Write(NodeFile,fleet);
                    using var local=TeamHttp(a.Address);
                    routineApi.Value=local;
                    const string goal="/exe конзолно приложение с много файлове";
                    var plan=new WorkPlan(form,"A",goal);
                    using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(90));
                    form.StartMonitor("A");
                    var exe=await BuildProgram(goal,"A",root,limit.Token,s=>form.SetStage(s,s.StartsWith("Пиша")),form.StreamPart,work:plan,decide:(_,_,_)=>throw new Exception("rewrite"));
                    form.EndMonitor("Готово");
                    Check(rejections==8,"eight HTTP 400 retries before EXE");
                    Check(peak==8&&plan.PairedCode&&AppSources(Path.GetDirectoryName(exe)!).Length==8,"eight simultaneous writers, eight compiled files");
                    using var proc=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true})!;
                    await proc.WaitForExitAsync(limit.Token);
                    Check(proc.ExitCode==0&&proc.StandardOutput.ReadToEnd().Trim()=="42","eight modules return 42");
                }finally{
                    routineApi.Value=null;LocalStore.Write(NodeFile,new[]{a,b});
                    foreach(var l in extra)l.Close();
                    try{await Task.WhenAll(servers);}catch(HttpListenerException){}catch(ObjectDisposedException){}
                }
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
