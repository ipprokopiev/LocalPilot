using System.Security.Principal;
using System.Runtime.InteropServices;
using Timer=System.Windows.Forms.Timer;

partial class Pilot {
    static object WindowsDefinition(object scheduler,Routine item){
        dynamic service=scheduler;
        dynamic def=service.NewTask(0);
        def.RegistrationInfo.Description="LocalPilot · Задача по график";
        using var identity=WindowsIdentity.GetCurrent();
        def.Principal.UserId=identity.Name;
        def.Principal.LogonType=3;
        def.Principal.RunLevel=0;
        def.Settings.StartWhenAvailable=true;
        def.Settings.DisallowStartIfOnBatteries=false;
        def.Settings.StopIfGoingOnBatteries=false;
        def.Settings.ExecutionTimeLimit="PT15M";
        def.Settings.MultipleInstances=2;
        dynamic trigger=def.Triggers.Create(item.Repeat switch{Cadence.Once or Cadence.Hourly=>1,Cadence.Daily=>2,_=>3});
        trigger.StartBoundary=item.Next!.Value.ToString("yyyy-MM-dd'T'HH:mm:ss",System.Globalization.CultureInfo.InvariantCulture);
        if(item.Repeat==Cadence.Hourly)trigger.Repetition.Interval="PT1H";
        if(item.Repeat==Cadence.Daily)trigger.DaysInterval=(short)1;
        if(item.Repeat is Cadence.Weekly or Cadence.Weekdays){
            trigger.WeeksInterval=(short)1;
            trigger.DaysOfWeek=(short)(item.Repeat==Cadence.Weekdays?62:1<<(int)item.Start.DayOfWeek);
        }
        dynamic action=def.Actions.Create(0);
        string exe=Environment.ProcessPath!;
        action.Path=exe;
        action.WorkingDirectory=AppContext.BaseDirectory;
        action.Arguments=(Path.GetFileNameWithoutExtension(exe).Equals("dotnet",StringComparison.OrdinalIgnoreCase)?
            "\""+Path.Combine(AppContext.BaseDirectory,"LocalPilot.dll")+"\" ":"")+"--scheduled "+item.Id.ToString("N");
        return def;
    }
    static void SetWindowsSchedule(Routine item,bool add){
        try{
            dynamic service=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service")!)!;
            service.Connect();
            dynamic folder=service.GetFolder(@"\");
            string key="LocalPilot."+item.Id.ToString("N");
            if(!add){folder.DeleteTask(key,0);return;}
            using var identity=WindowsIdentity.GetCurrent();
            folder.RegisterTaskDefinition(key,WindowsDefinition((object)service,item),6,identity.Name,null,3,null);
        }catch(Exception e)when(!add&&e.HResult==unchecked((int)0x80070002)){}
        catch(Exception e){throw new InvalidOperationException("Windows не прие промяната в графика. "+e.Message,e);}
    }
    static void NotifySchedule(NotifyIcon icon,Routine r,RunLog logEntry){
        icon.Visible=true;
        icon.ShowBalloonTip(9000,Clip(r.Title,60),Clip(r.Kind==RoutineType.Reminder&&logEntry.State=="Готово"?
            logEntry.Result:logEntry.State+" · Виж резултата в LocalPilot → График → История.",220),
            logEntry.State=="Грешка"?ToolTipIcon.Error:ToolTipIcon.Info);
    }
    static void RunScheduledWorker(Guid id){
        try{
            var result=Task.Run(()=>ExecuteRoutine(id,false,true,CancellationToken.None)).GetAwaiter().GetResult();
            if(result is not {} done)return;
            if(done.Log.State!="Готово")Environment.ExitCode=1;
            using var icon=new NotifyIcon{Icon=SystemIcons.Information,Text="LocalPilot"};
            using var clock=new Timer{Interval=12000};
            using var context=new ApplicationContext();
            clock.Tick+=(_,_)=>context.ExitThread();
            clock.Start();
            NotifySchedule(icon,done.Task,done.Log);
            Application.Run(context);
        }catch(Exception e){Diagnostics.Error("schedule.worker",e);Environment.ExitCode=1;}
    }
    readonly Timer scheduleClock=new(){Interval=15000},noticeClock=new(){Interval=12000};
    readonly NotifyIcon scheduleIcon=new(){Icon=SystemIcons.Information,Text="LocalPilot"};
    CancellationTokenSource? scheduleStop;
    Guid? runningRoutine;
    event Action? ScheduleChanged;
    void InitSchedules(){
        noticeClock.Tick+=(_,_)=>{noticeClock.Stop();scheduleIcon.Visible=false;};
        scheduleClock.Tick+=async(_,_)=>await RunDue();
        Shown+=async(_,_)=>{scheduleClock.Start();await RunDue();};
        FormClosing+=(_,_)=>scheduleStop?.Cancel();
        Disposed+=(_,_)=>{scheduleClock.Dispose();noticeClock.Dispose();scheduleIcon.Dispose();};
    }
    async Task RunDue(){
        if(active!=null||scheduleStop!=null||IsDisposed)return;
        try{
            foreach(var item in Routines().Where(x=>x.Enabled&&x.Next<=DateTime.Now)){
                if(IsDisposed||active!=null||scheduleStop!=null)break;
                await StartRoutine(item.Id,false);
            }
        }catch(Exception ex){Diagnostics.Error("schedule.timer",ex);}
    }
    async Task StartRoutine(Guid id,bool manual){
        if(scheduleStop!=null)return;
        using var stop=new CancellationTokenSource();
        scheduleStop=stop;runningRoutine=id;
        try{
            ScheduleChanged?.Invoke();
            var result=await Task.Run(()=>ExecuteRoutine(id,manual,false,stop.Token));
            if(!IsDisposed&&result is {} done){
                status.Text=done.Task.Title+" · "+done.Log.State+" · График → История";
                noticeClock.Stop();noticeClock.Start();
                NotifySchedule(scheduleIcon,done.Task,done.Log);
            }
        }catch(Exception e){
            Diagnostics.Error("schedule.run",e);
            if(!IsDisposed&&manual)MessageBox.Show("Не успях да стартирам задачата. "+e.Message,"График");
        }finally{
            runningRoutine=null;scheduleStop=null;
            if(!IsDisposed)ScheduleChanged?.Invoke();
        }
    }
}
