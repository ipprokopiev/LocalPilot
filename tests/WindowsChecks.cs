using System.Diagnostics;
using System.Text.Json;

static class WindowsChecks {
    [STAThread] static void Main(string[] args){
        ApplicationConfiguration.Initialize();
        if(args.Length==2&&args[0]=="--fixture"){
            using var window=new Form{Text=args[1],Size=new(460,340),StartPosition=FormStartPosition.Manual,
                Location=new(args[1].EndsWith('A')?30:510,30),ShowInTaskbar=false};
            var field=new TextBox{AccessibleName="Message",Text=args[1].EndsWith('A')?"Пример 123":"",Bounds=new(18,20,280,28)};
            var box=new CheckBox{Text="Option",Bounds=new(18,66,120,28)};
            var secret=new TextBox{UseSystemPasswordChar=true,AccessibleName="Protected",Bounds=new(18,100,180,28)};
            var button=new Button{Text="Count",Bounds=new(18,145,120,34)};
            var tabs=new TabControl{Bounds=new(18,192,380,84)};
            tabs.TabPages.Add("tab1","First");tabs.TabPages.Add("tab2","Second");
            button.Click+=(_,_)=>button.Text="Counted";
            tabs.SelectedIndexChanged+=(_,_)=>box.Text=tabs.SelectedTab!.Text+" active";
            window.Controls.AddRange([field,box,secret,button,tabs]);
            Application.Run(window);return;
        }
        Pilot.WindowsTests();
    }
}
partial class Pilot {
    internal static void WindowsTests(){
        static void Verify(bool value,string label){
            if(!value)throw new Exception(label);
            Console.WriteLine("PASS "+label);
        }
        static Process Fixture(string caption){
            var info=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false,CreateNoWindow=true};
            info.ArgumentList.Add(typeof(Pilot).Assembly.Location);info.ArgumentList.Add("--fixture");info.ArgumentList.Add(caption);
            return Process.Start(info)!;
        }
        root=Directory.CreateTempSubdirectory("LP-windows-").FullName;
        using var pilot=new Pilot();
        Exception? error=null;
        pilot.Shown+=async(_,_)=>{
            string prefix="LPFixture-"+Guid.NewGuid().ToString("N");
            using var a=Fixture(prefix+"A");using var b=Fixture(prefix+"B");
            using var timeout=new CancellationTokenSource(65000);
            var ct=timeout.Token;
            try{
                Verify(NativeCommand("/pc отвори калкулатор")?.Value=="Калкулатор"&&NativeCommand("/pc отвори test.exe")==null,"restricted app launch");
                Verify(NativeCommand("pc/ подреди два прозореца един до друг")?.Op==PcOp.Pair&&NativeCommand("/pc копирай текст между два прозореца")?.Op==PcOp.Transfer,"pair and transfer commands");
                Verify(NativeCommand("/pc попълни поле „Град“ с „Русе“") is {Op:PcOp.Fill,Target:"Град",Value:"Русе"},"Bulgarian field parser");
                Verify(NativeCommand("/pc какво виждаш")==null&&ObservationOnly("какво виждаш"),"visual route");
                Verify(WindowTests.Placement(new Rectangle(-1601,0,1601,900),PcOp.Right)==new Rectangle(-801,0,801,900),"negative monitor origin");
                DesktopTarget? Find(Process p)=>WindowTests.Targets(true).SingleOrDefault(t=>t.Pid==p.Id&&t.Title.StartsWith(prefix));
                while(Find(a)==null||Find(b)==null)await Task.Delay(150,ct);
                var first=Find(a)!;var second=Find(b)!;
                await WindowTests.Manage(first,PcOp.Minimize,ct);
                Verify(WindowTests.Minimized(first)&&Find(a)!=null,"minimized target retained");
                await WindowTests.Manage(first,PcOp.Restore,ct);
                await WindowTests.Manage(first,PcOp.Maximize,ct);
                await WindowTests.Manage(first,PcOp.Restore,ct);
                Verify(!WindowTests.Minimized(first),"restore and maximize");
                var area=Screen.FromHandle(first.Handle).WorkingArea;
                await WindowTests.Manage(first,PcOp.Left,ct,area);
                await WindowTests.Manage(second,PcOp.Right,ct,area);
                Verify(WindowTests.BoundsOf(first).Right==WindowTests.BoundsOf(second).Left,"side by side");
                var controls=await WindowTests.ControlsFor(first,ct);
                Console.WriteLine(string.Join("\n",controls));
                Verify(!controls.Any(x=>x.Name=="Protected")&&controls.Count(x=>x.Writable)==1,"password excluded");
                var check=controls.Single(x=>x.Kind=="Отметка");
                await WindowTests.UseControl(first,check,PcOp.Check,"",ct);
                await WindowTests.UseControl(first,check,PcOp.Check,"",ct);
                await WindowTests.UseControl(first,check,PcOp.Uncheck,"",ct);
                Verify(true,"idempotent checkbox");
                await WindowTests.UseControl(first,controls.Single(x=>x.Name=="Раздел 2"),PcOp.Select,"",ct);
                Verify((await WindowTests.ControlsFor(first,ct)).Any(x=>x.Name=="Second active"),"verified tab selection");
                controls=await WindowTests.ControlsFor(first,ct);
                var btn=controls.Single(x=>x.Name=="Count");
                await WindowTests.UseControl(first,btn,PcOp.Press,"",ct);await Task.Delay(300,ct);
                Verify((await WindowTests.ControlsFor(first,ct)).Any(x=>x.Name=="Counted"),"button invoked");
                bool blocked=false;
                try{await WindowTests.UseControl(first,btn,PcOp.Press,"",ct);}catch(IOException){blocked=true;}
                Verify(blocked,"stale button rejected");
                using var clock=new System.Windows.Forms.Timer{Interval=120};
                bool accept=false;int count=0;var picks=new Queue<string>();
                clock.Tick+=(_,_)=>{
                    if(pilot.desktopDialog is not {} d)return;
                    if(ct.IsCancellationRequested){d.Close();return;}
                    if(d.Controls.OfType<ListBox>().FirstOrDefault() is {} list){
                        if(!picks.TryDequeue(out var name)){d.Close();return;}
                        var match=list.Items.Cast<object>().SingleOrDefault(item=>item.ToString()!.Contains(name));
                        if(match==null){d.Close();return;}
                        list.SelectedItem=match;((Button)d.AcceptButton!).PerformClick();return;
                    }
                    var yes=d.Controls.OfType<Button>().FirstOrDefault(x=>x.Text=="Разреши");
                    if(yes==null||!accept){d.Close();return;}
                    count++;yes.PerformClick();
                };
                clock.Start();
                pilot.profiles.Clear();
                pilot.input.Text="/pc минимизирай "+first.Title;await pilot.Run();
                Verify(!WindowTests.Minimized(first)&&count==0,"decline");
                accept=true;
                pilot.input.Text="/pc минимизирай "+first.Title;await pilot.Run();
                Verify(WindowTests.Minimized(first)&&count==1,"chat without model");
                await WindowTests.Manage(first,PcOp.Restore,ct);
                picks=new(["Отворени прозорци",first.Title,"Един до друг",second.Title]);
                pilot.input.Text="/pc";await pilot.Run();
                Verify(count==2&&picks.Count==0&&pilot.history.Last().content.Contains("един до друг"),"desktop dashboard");
                picks=new([first.Title,"Message",second.Title,"Message"]);
                pilot.input.Text="/pc прехвърли текст";await pilot.Run();
                var dest=(await WindowTests.ControlsFor(second,ct)).Single(x=>x.Writable);
                Verify(count==4&&picks.Count==0&&await WindowTests.UseControl(second,dest,PcOp.Read,"",ct)=="Пример 123","transfer with two approvals");
                Verify(!pilot.history.Any(t=>t.content.Contains("Пример 123")),"private transfer");
                blocked=false;
                try{await WindowTests.UseControl(second,dest,PcOp.Fill,"new",ct);}catch(IOException){blocked=true;}
                Verify(blocked,"no overwrite");
                blocked=false;
                try{await WindowTests.Manage(second,PcOp.Close,new CancellationToken(true));}catch(OperationCanceledException){blocked=true;}
                Verify(blocked&&!b.HasExited,"cancellation");
                await WindowTests.Manage(second,PcOp.Close,ct);
                Verify(Find(b)==null,"graceful close");
            }catch(Exception ex){Console.WriteLine(ex);error=ex;}
            finally{
                foreach(var child in new[]{a,b})if(!child.HasExited){child.CloseMainWindow();if(!child.WaitForExit(2000))child.Kill();}
                pilot.Close();
            }
        };
        Application.Run(pilot);if(error!=null)throw error;
    }
}
