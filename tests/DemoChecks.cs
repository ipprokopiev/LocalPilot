using System.Diagnostics;
using System.Collections.Concurrent;
static class DemoChecks {
    [STAThread] static void Main(string[] args){
        ApplicationConfiguration.Initialize();
        if(args is ["--demo-test",var title]){
            using var w=new Form{Text=title,TopMost=true,Size=new(360,285),StartPosition=FormStartPosition.Manual,Location=new(40,40)};
            var btn=new Button{Text="Count",Name="Counter",Bounds=new(15,15,120,40)};
            var check=new CheckBox{Text="Option",Name="Opt",Bounds=new(15,65,125,34)};
            var status=new TextBox{AccessibleName="Result",Name="Result",ReadOnly=true,Text="0",Bounds=new(15,110,220,32)};
            var secret=new TextBox{AccessibleName="Protected",UseSystemPasswordChar=true,Bounds=new(15,150,175,30)};
            var message=new TextBox{AccessibleName="Message",Name="Message",Bounds=new(15,186,175,30)};
            int count=0;btn.Click+=(_,_)=>status.Text=(++count).ToString();
            w.Controls.AddRange([btn,check,status,secret,message]);Application.Run(w);return;
        }
        Pilot.TestDemo();
    }
}
partial class Pilot {
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern void mouse_event(uint flags,uint x,uint y,uint buttons,nuint extra);
    [System.Runtime.InteropServices.DllImport("user32.dll",EntryPoint="WindowFromPoint")] static extern nint DemoHit(Point p);
    static partial class WindowTests {public static bool FixtureOwns(DesktopTarget t,nint h)=>Belongs(t,h);}
    internal static void TestDemo(){
        root=Directory.CreateTempSubdirectory("LP-demo-").FullName;
        using var form=new Pilot();Exception? error=null;
        static void Check(bool success,string label){
            if(!success)throw new Exception(label);
            Console.WriteLine("PASS "+label);
        }
        form.Shown+=async(_,_)=>{
            string title="LP-Test-"+Guid.NewGuid().ToString("N");
            using var child=Process.Start(new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false,CreateNoWindow=true,ArgumentList={typeof(Pilot).Assembly.Location,"--demo-test",title}})!;
            using var timeout=new CancellationTokenSource(55000);
            var ct=timeout.Token;
            try{
                await Task.Delay(2500);form.detect.Stop();form.resourceClock.Stop();
                var t=WindowTests.Targets().Single(x=>x.Pid==child.Id&&x.Title==title);
                if(!WindowTests.DemoFocused(t)){
                    var oldCursor=Cursor.Position;
                    var bounds=WindowTests.BoundsOf(t);
                    var pos=new Point(bounds.Left+15,bounds.Top+15);Cursor.Position=pos;await Task.Delay(80,ct);
                    if(Cursor.Position!=pos||!WindowTests.FixtureOwns(t,DemoHit(pos)))throw new Exception("Test window obscured");
                    mouse_event(2,0,0,0,0);mouse_event(4,0,0,0,0);Cursor.Position=oldCursor;
                    await Task.Delay(200,ct);
                }
                await WindowTests.Manage(t,PcOp.Focus,ct);
                var items=await WindowTests.ControlsFor(t,ct);
                Check(!items.Any(i=>i.Name=="Protected"),"exclude passwords");
                using var stop=CancellationTokenSource.CreateLinkedTokenSource(ct);
                var q=new ConcurrentQueue<DemoStep>();
                var ready=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var recording=WindowTests.RecordDemo(t,s=>{Console.WriteLine("event "+s);q.Enqueue(s);},()=>ready.TrySetResult(),stop.Token);
                await ready.Task.WaitAsync(ct);
                async Task ClickFixture(string name){
                    var old=Cursor.Position;
                    var point=await Task.Run(()=>System.Windows.Automation.AutomationElement.FromHandle(t.Handle).FindFirst(System.Windows.Automation.TreeScope.Descendants,new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.NameProperty,name)).GetClickablePoint());
                    var here=new Point((int)point.X,(int)point.Y);
                    Cursor.Position=here;await Task.Delay(80,ct);
                    if(!WindowTests.DemoFocused(t)||Cursor.Position!=here||!WindowTests.FixtureOwns(t,DemoHit(here)))throw new Exception("Test window obscured");
                    mouse_event(2,0,0,0,0);
                    try{await Task.Delay(180,ct);}finally{mouse_event(4,0,0,0,0);}
                    await Task.Delay(220,ct);
                    if(Cursor.Position==here)Cursor.Position=old;
                }
                await ClickFixture("Count");
                await Task.Delay(600,ct);
                await ClickFixture("Option");
                await Task.Delay(850,ct);
                stop.Cancel();await recording;
                Check(q.Count==2&&q.First().Op==PcOp.Press&&q.Last().Op==PcOp.Check,"captured button and checkbox");
                var steps=q.ToList();
                var recipe=new DemoRecipe("Проба",DemoProgram(t),steps);
                SaveDemos([recipe]);
                Check(ReadDemos().Single().Steps.SequenceEqual(steps),"persist and reload");
                await WindowTests.Manage(t,PcOp.Right,ct,Screen.FromHandle(t.Handle).WorkingArea);
                await WindowTests.Manage(t,PcOp.Focus,ct);
                foreach(var step in steps)await WindowTests.DemoAction(t,step,"",ct);
                await Task.Delay(350,ct);
                Check(await WindowTests.UseControl(t,items.Single(i=>i.Name=="Result"),PcOp.Read,"",ct)=="2","replay after move");
                Check(q.Count==2,"no recording after stop");
                var fill=WindowTests.DemoFromItem(items.Single(i=>i.Name=="Message"),PcOp.Fill);
                await WindowTests.DemoAction(t,fill,"example",ct);
                bool blocked=false;
                try{await WindowTests.DemoAction(t,fill,"overwritten",ct);}catch(IOException){blocked=true;}
                Check(blocked,"no overwrite");
                Check(!DemoSafe("Изтрий")&&!DemoSafe("Send")&&!DemoSafe("Парола"),"sensitive labels");
                try{await WindowTests.DemoAction(t,steps[0] with{Name="Other"},"",ct);throw new Exception("missing control accepted");}catch(IOException){Check(true,"missing control");}
                try{await WindowTests.DemoAction(t,steps[0],"",new CancellationToken(true));throw new Exception("cancel failed");}catch(OperationCanceledException){Check(true,"cancel");}
                await WindowTests.Manage(t,PcOp.Left,ct,Screen.FromHandle(t.Handle).WorkingArea);
                async Task<List<DemoStep>> RecordFromPanel(bool panic){
                    using var monitor=new System.Windows.Forms.Timer{Interval=150};
                    Exception? failure=null;
                    int ticks=0;
                    monitor.Tick+=async(_,_)=>{
                        if(form.desktopDialog is not Sheet panel||!panel.Visible)return;
                        if(++ticks<4)return;
                        monitor.Stop();
                        try{
                            if(panic){
                                var msg=Message.Create(form.Handle,0x312,PanicKey,0);
                                form.WndProc(ref msg);return;
                            }
                            if(!WindowTests.DemoFocused(t))throw new Exception("Test window focus lost");
                            await ClickFixture("Option");
                            await Task.Delay(350,ct);
                            panel.Controls.OfType<Button>().Single(b=>b.Text=="Готово").PerformClick();
                        }catch(Exception e){failure=e;panel.DialogResult=DialogResult.Cancel;}
                    };
                    monitor.Start();
                    var recorded=await form.CaptureDemo(form,t,60);
                    if(failure!=null)throw failure;
                    return recorded;
                }
                var fromPanel=await RecordFromPanel(false);
                Check(fromPanel is [{Op:PcOp.Uncheck}],"visible recording dialog");
                Check((await RecordFromPanel(true)).Count==0&&form.desktopDialog==null,"emergency message cancels capture");
                form.ClearChat();form.SetAutonomy(Autonomy.Standard);form.save.Checked=true;
                using var driver=new System.Windows.Forms.Timer{Interval=210};
                bool allow=false,previewed=false;
                driver.Tick+=(_,_)=>{
                    foreach(var dialog in form.OwnedForms.OfType<Sheet>()){
                        if(dialog.Text=="Демонстрации"){
                            var box=dialog.Controls.OfType<ComboBox>().Single();
                            box.SelectedItem=t;
                            var count=dialog.Controls.OfType<NumericUpDown>().Single(n=>n.Maximum==10);
                            count.Value=2;
                            using var screen=new Bitmap(dialog.Width,dialog.Height);dialog.DrawToBitmap(screen,dialog.ClientRectangle);
                            screen.Save(Path.Combine(AppContext.BaseDirectory,"demo.png"),System.Drawing.Imaging.ImageFormat.Png);
                            var play=dialog.Controls.OfType<Button>().Single(b=>b.Text.Contains("Изпълни"));
                            if(!play.Enabled)dialog.DialogResult=DialogResult.Cancel;else play.PerformClick();
                        }else if(dialog.Text=="Да повторя ли демонстрацията?"){
                            previewed=true;dialog.DialogResult=allow?DialogResult.OK:DialogResult.Cancel;
                        }else dialog.DialogResult=DialogResult.Cancel;
                    }
                };
                driver.Start();
                form.input.Text="/demo Проба";await form.Run();
                Check(previewed&&form.history.Count==0,"decline before playback");
                allow=true;form.input.Text="/демо Проба";await form.Run();
                Console.WriteLine(form.log.Text[^Math.Min(form.log.TextLength,240)..]);
                Check(form.history.Last().Plan?.Caption=="Готово"&&form.active==null,"run demo from chat");
                Check(await WindowTests.UseControl(t,items.Single(i=>i.Name=="Result"),PcOp.Read,"",ct)=="4","two repetitions");
                form.SetAutonomy(Autonomy.Observe);previewed=false;
                form.input.Text="/demo Проба";await form.Run();
                Check(!previewed,"blocked in observe");
            }catch(Exception e){Console.WriteLine(e);error=e;}
            finally{if(!child.HasExited){child.CloseMainWindow();if(!child.WaitForExit(2000))child.Kill();}form.Close();}
        };
        Application.Run(form);if(error!=null)throw error;
    }
}
