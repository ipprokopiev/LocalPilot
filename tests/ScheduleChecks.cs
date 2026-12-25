static class ScheduleChecks {
    [STAThread] static void Main(string[] args){
        if(args is ["--document-read",var ext]){Pilot.TestWorkerWrap(ext);return;}
        ApplicationConfiguration.Initialize();
        Pilot.TestSchedules();
    }
}
partial class Pilot {
    internal static void TestWorkerWrap(string ext)=>DocumentWorker(ext);
    internal static void TestSchedules(){
        root=Directory.CreateTempSubdirectory("LP-schedules-").FullName;
        void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);}
        var friday=new DateTime(2026,1,16,9,30,0);
        Check(NextTime(friday,Cadence.Weekdays,friday.AddMinutes(1))==friday.AddDays(3),"skip weekend");
        Check(NextTime(friday,Cadence.Weekly,friday.AddDays(13))==friday.AddDays(14),"weekly");
        Check(NextTime(friday,Cadence.Hourly,friday.AddMinutes(3001))==friday.AddHours(51),"hourly");
        var past=DateTime.Now.AddDays(-4);
        var id=Guid.NewGuid();
        var r=new Routine(id,"Тест на графика",RoutineType.Reminder,"Напомняне","","",Cadence.Once,past,past,true,false,Guid.Empty);
        dynamic service=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service")!)!;
        service.Connect();
        foreach(var c in Enum.GetValues<Cadence>()){
            dynamic def=WindowsDefinition((object)service,r with{Repeat=c,Next=friday.AddYears(2)});
            string xml=def.XmlText;
            Check(xml.Contains("--scheduled "+id.ToString("N"))&&!xml.Contains("Напомняне")&&xml.Contains("InteractiveToken"),"Windows definition "+c);
        }
        SaveRoutine(null,r);
        Check(ExecuteRoutine(id,false,true,default).Result==null,"no worker without opt-in");
        var runs=Task.WhenAll(Enumerable.Range(0,6).Select(i=>Task.Run(()=>ExecuteRoutine(id,false,false,default)))).Result;
        Check(runs.Count(x=>x!=null)==1&&RunHistory(id).Single().Result==r.Text&&!ReadRoutine(id)!.Enabled,"concurrent single execution");
        SaveRoutine(ReadRoutine(id),r with{Repeat=Cadence.Daily});
        ExecuteRoutine(id,false,false,default).Wait();
        var saved=ReadRoutine(id)!;
        Check(saved.Next>DateTime.Now&&saved.Next<=DateTime.Now.AddDays(1)&&RunHistory(id).Count==2,"catch up once");
        SaveRoutine(saved,saved with{Enabled=false,Next=past});
        Check(ExecuteRoutine(id,false,false,default).Result==null,"paused");
        try{SaveRoutine(saved,null);throw new Exception("stale edit accepted");}catch(IOException){}
        var file=Path.Combine(root,"test.txt");
        File.WriteAllText(file,"Складова наличност 7159 броя.");
        SaveRoutine(ReadRoutine(id),r with{Kind=RoutineType.Extract,File=file,Enabled=false});
        var doc=Task.Run(()=>ExecuteRoutine(id,true,false,default)).Result!.Value.Log;
        Check(doc.Result.Contains("7159")&&ReadRoutine(id)!.Next==past,"manual document extraction "+doc.Result);
        File.Delete(file);
        Check(ExecuteRoutine(id,true,false,default).Result!.Value.Log.State=="Грешка","missing file");
        for(int i=0;i<32;i++)RecordRun(id,new(Guid.NewGuid(),DateTimeOffset.Now,"Готово",i.ToString(),true));
        Check(RunHistory(id).Count==30&&RunHistory(id)[0].Result=="31","history limit");
        if(Environment.GetEnvironmentVariable("LP_TEST_MODEL") is string modelName){
            SaveRoutine(ReadRoutine(id),r with{Kind=RoutineType.Prompt,Text="Отговори само с числото 731.",Model=modelName,Enabled=false});
            var ai=Task.Run(()=>ExecuteRoutine(id,true,false,default)).Result!.Value.Log;
            Check(ai.State=="Готово"&&ai.Result.Contains("731"),"live Ollama "+ai.Result);
        }
        RecordRun(id,new(Guid.NewGuid(),DateTimeOffset.Now,"В процес","",false));
        using(var lease=LockRoutine(id))Check(VisibleHistory(id)[0].State=="В процес","active worker preserved");
        Check(VisibleHistory(id)[0].State=="Прекъсната"&&RunHistory(id)[0].State=="Прекъсната","recover interrupted run");
        SaveRoutine(ReadRoutine(id),null);
        Check(Routines().Count==0&&RunHistory(id).Count==0,"delete");
        using var form=new Pilot();
        Exception? error=null;
        form.Shown+=async(_,_)=>{
            try{
                await Task.Delay(1800);
                using var timer=new System.Windows.Forms.Timer{Interval=300};
                int step=0;
                timer.Tick+=(_,_)=>{
                    if(form.OwnedForms.FirstOrDefault(x=>x.Text=="Задачи по график") is not Form d)return;
                    if(++step==1){
                        d.Controls.OfType<Button>().First(b=>b.Text.Contains("Нова")).PerformClick();
                    }else if(step==2){
                        var editor=d.OwnedForms.Single();
                        var fields=editor.Controls.OfType<Panel>().Single().Controls.OfType<TextBox>().ToList();
                        fields.Single(x=>!x.Multiline).Text="Сутрешна справка";
                        fields.Single(x=>x.Multiline).Text="Преглед на дневния отчет";
                        editor.Controls.OfType<Button>().Single(b=>b.Text=="Запази").PerformClick();
                    }else{
                        timer.Stop();d.Close();
                    }
                };
                timer.Start();form.ShowSchedules(form);
                Check(Routines().Single().Title=="Сутрешна справка","UI creation");
            }catch(Exception e){error=e;}finally{form.Close();}
        };
        Application.Run(form);if(error!=null)throw error;
    }
}
