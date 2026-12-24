static class ChatUpdateChecks {
    [STAThread] static void Main(){
        ApplicationConfiguration.Initialize();
        Pilot.TestChatUpdate();
    }
}
partial class Pilot {
    internal static void TestChatUpdate(){
        const string example="pc/ обнови localpilot до последна версия";
        foreach(var text in new[]{example,"/pc обнови LocalPilot до последната версия","/update","Обнови LocalPilot!","актуализирай LocalPilot до най-новата версия"})
            if(!IsUpdateCommand(text))throw new Exception(text);
        foreach(var text in new[]{"не обнови LocalPilot","как да обновя LocalPilot","/pc обнови сайта","обнови LocalPilot и изтрий файла","/edit обнови LocalPilot"})
            if(IsUpdateCommand(text))throw new Exception(text);
        Console.WriteLine("PASS routing and negative cases");
        root=Directory.CreateTempSubdirectory("LP-update-").FullName;
        using var form=new Pilot();
        Exception? error=null;
        form.Shown+=async(_,_)=>{
            try{
                form.autoUpdates.Checked=false;
                bool deferred=false;
                using var timer=new System.Windows.Forms.Timer{Interval=120};
                timer.Tick+=(_,_)=>{
                    foreach(var d in form.OwnedForms){
                        var b=d.Controls.OfType<Button>().FirstOrDefault(x=>x.Text=="По-късно");
                        if(b!=null){deferred=true;b.PerformClick();break;}
                    }
                };
                timer.Start();
                form.input.Text=example;
                var run=form.Run();
                if(!ReferenceEquals(form.releaseCheck,form.FetchRelease()))throw new Exception("concurrent check");
                await run;
                var reply=form.history.Last().content;
                Console.WriteLine(reply);
                if(form.IsDisposed||form.autoUpdates.Checked||form.history.First().content!=example)throw new Exception("chat state");
                if(InstalledVersion.ToString(3)=="9.9.0"){
                    if(!deferred||form.pendingRelease is not {} p||!File.Exists(p.path)||!reply.Contains("проверих"))throw new Exception("no verified download");
                    Console.WriteLine("PASS verified download and defer");
                }else if(!reply.Contains("няма по-нова")&&!reply.Contains("последната версия"))throw new Exception("unexpected result");
                Console.WriteLine("PASS chat and shared check");
            }catch(Exception e){error=e;}
            finally{form.Close();}
        };
        Application.Run(form);
        if(error!=null)throw new Exception("Chat update",error);
    }
}
