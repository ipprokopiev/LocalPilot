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
            foreach(string text in new[]{"startup","ui.recovered","model.waiting","model.end","task.error","CS0103","repair.duplicate","shutdown"})
                Require(report.Contains(text),text);
            Require(!report.Contains("PRIVATE_DATA")&&!report.Contains(root),"no model alias, source, paths or error message");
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
