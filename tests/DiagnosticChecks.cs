static class DiagnosticChecks {
    [STAThread] static void Main()=>Pilot.CheckDiagnostics();
}

partial class Pilot {
    internal static void CheckDiagnostics(){
        ApplicationConfiguration.Initialize();
        root=Directory.CreateTempSubdirectory("LocalPilot-diagnostic-test-").FullName;
        try{
            void Require(bool ok,string name){
                if(!ok)throw new Exception(name);
                Console.WriteLine("PASS "+name);
            }
            Directory.CreateDirectory(Diagnostics.Folder);
            string old=Path.Combine(Diagnostics.Folder,"pilot-abcdefabcdef-1.log");
            File.WriteAllText(old,"STALE");
            File.SetLastWriteTimeUtc(old,DateTime.UtcNow.AddDays(-9));
            File.WriteAllText(Path.Combine(Diagnostics.Folder,"unrelated.log"),"PRIVATE_DATA");
            using(var log=new Diagnostics()){
                Diagnostics.Begin(Job.Code);
                Diagnostics.Phase("build","active");
                var child=Path.Combine(AppContext.BaseDirectory,"EarlyExit.exe");
                var result=Task.Run(()=>WindowTests.Run(child,"",default,new TestSession("test",(_,_)=>false),"test")).GetAwaiter().GetResult();
                Diagnostics.Test(result);
                Require(!result.Passed&&result.Startup is {Reason:LaunchState.EarlyExit,ExitCode:42},"recognize real exit before window");
                var watch=new RetryWatch();
                Require(!watch.Startup(result.Startup)&&watch.Startup(result.Startup),"pause after equivalent failed launches");
                Require(!watch.Startup(null)&&!watch.Startup(result.Startup),"reset launch streak");
                Require(Enumerable.Range(1,10).Where(_=>watch.Invalid()).SequenceEqual([10]),"pause after ten rejected edits");
                watch.Applied();
                Require(!watch.Invalid(),"reset rejection streak");
                Require(watch.NewMethod("a",3,"CS0200")&&!watch.NewMethod("a",3,"CS0200")&&watch.NewMethod("b",3,"CS0200"),"avoid repeated method rewrite");
                Diagnostics.Rejection(new InvalidDataException("Старият текст не съвпада с ред 4. PRIVATE_DATA"));
                Diagnostics.RepairMode(7,true,2);
                Diagnostics.ModelCancelled();
                using(var call=Diagnostics.Request("PRIVATE_DATA:latest",true,false)!){
                    call.Part(12);
                    call.Tick(Environment.TickCount64+46000);
                    Diagnostics.Build(1,"C:\\PRIVATE_DATA\\Program.cs(1,2): error CS0103: PRIVATE_DATA");
                    Diagnostics.Error("task.error",new InvalidOperationException("PRIVATE_DATA"));
                    var state=new RepairState(["test"]);
                    state.Observe("PRIVATE_DATA");state.Observe("PRIVATE_DATA");
                    // Deliberately stop the test process's WinForms message pump.
                    Thread.Sleep(17500);
                    Require(ReadReport().Contains("ui.unresponsive"),"live report while UI is blocked");
                    Application.DoEvents();
                    Thread.Sleep(1500);
                    call.Complete();
                }
                Diagnostics.End(20000);
            }
            var report=ReadReport();
            foreach(var text in new[]{"state=EarlyExit","exit=0x0000002A","reason=EarlyExit","CS0103@1,2","reason=sourceMismatch","mode=method line=7 models=2","model.cancelled"})
                Require(report.Contains(text),text);
            foreach(string text in new[]{"startup","ui.recovered","model.waiting","model.end","task.error","CS0103","repair.duplicate","shutdown"})
                Require(report.Contains(text),text);
            Require(!report.Contains("PRIVATE_DATA")&&!report.Contains(root),"no model alias, source, paths or error message");
            Require(!LanReports.Read().Auto&&LanReports.Read().Bind=="","LAN disabled by default");
            Require(LanReports.Trigger("x ollama.400 cause=context")&&LanReports.Trigger("x ui.unresponsive delayMs=16000")&&!LanReports.Trigger("x model.progress"),"LAN automatic triggers");
            try{LanReports.Parse("8.8.8.8");throw new Exception("accepted public endpoint");}catch(InvalidDataException){Require(true,"block public destination");}
            var packet=Support.Prepare(report,false);
            Require(!packet.Body.Contains("ui.unresponsive")&&!packet.WebUrl.Contains("PRIVATE_DATA"),"issue contains encrypted report only");
            var ticket=Support.Post(packet,(args,input)=>{
                Require(input==packet.Body&&args.SequenceEqual(new[]{"issue","create","--repo","github.com/ipprokopiev/LocalPilot","--title",packet.Title,"--body-file","-"}),"GitHub destination and stdin");
                return Task.FromResult(Support.Issues+"/42");
            }).GetAwaiter().GetResult();
            Require(ticket==42,"issue confirmation");
            string large=Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(200000))+"\nLATEST_EVENT";
            var web=Support.Prepare(large,true);
            var cli=Support.Prepare(large,false);
            Require(web.Shortened&&web.WebUrl.Length<6000&&cli.Shortened&&cli.Body.Length<64000,"size limits");
            if(Support.Owner){
                Task.Run(async()=>{
                    using var listener=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,0);
                    listener.Start();using var stop=new CancellationTokenSource(15000);
                    var accept=LanReports.Receive(listener,stop.Token,true);
                    await LanReports.Send(System.Net.IPAddress.Loopback,((System.Net.IPEndPoint)listener.LocalEndpoint).Port,report);
                    stop.Cancel();try{await accept;}catch(OperationCanceledException){}
                    var text=File.ReadAllText(Directory.GetFiles(LanReports.Inbox,"*.lpdiag").Single());
                    Require(!text.Contains("ui.unresponsive")&&Support.Open(System.Text.Json.JsonSerializer.Deserialize<string>(text)!)==report,"LAN encrypted delivery and confirmation");
                }).GetAwaiter().GetResult();
                Require(Support.Open(packet.Body)==report,"read exact report on owner's PC");
                Require(Support.Open(web.Body).EndsWith("LATEST_EVENT")&&Support.Open(cli.Body).EndsWith("LATEST_EVENT"),"preserve newest entries");
                bool rejected=false;
                try{Support.Open(packet.Body[..^8]+"AAAAAAAA");}
                catch(System.Security.Cryptography.CryptographicException){rejected=true;}
                Require(rejected,"reject changed report");
            }
            Require(!File.Exists(old)&&File.Exists(Path.Combine(Diagnostics.Folder,"unrelated.log")),"retention only touches managed logs");
            using(var window=new DiagnosticReport()){
                window.ShowInTaskbar=false;window.Opacity=0;window.Show();
                Application.DoEvents();
                var preview=window.Controls.OfType<Panel>().SelectMany(p=>p.Controls.OfType<TextBox>()).Single();
                Require(preview.Text.Contains("ui.unresponsive")&&preview.ReadOnly,"report preview");
                window.Close();
            }
            for(int i=0;i<9;i++){
                using var another=new Diagnostics();
                Diagnostics.Begin(Job.Chat);
            }
            Require(Diagnostics.Files().Length==8,"bounded log count");
        }finally{Directory.Delete(root,true);}
    }
}
