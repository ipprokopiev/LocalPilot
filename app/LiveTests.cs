partial class Pilot {
    sealed record TestEvent(string Text,byte[]? Image=null,bool? Passed=null,bool End=false);
    sealed class TestView:Panel {
        readonly PictureBox preview=new(){Dock=DockStyle.Fill,SizeMode=PictureBoxSizeMode.Zoom,BackColor=Color.FromArgb(242,245,250)};
        readonly Label title=new(){Dock=DockStyle.Fill,Font=F(17,true),TextAlign=ContentAlignment.MiddleLeft};
        readonly Label action=new(){Dock=DockStyle.Top,Height=66,Font=F(15,true),AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft};
        readonly RichTextBox history=new(){Dock=DockStyle.Bottom,ReadOnly=true,DetectUrls=false,BorderStyle=BorderStyle.None,Font=F(14),BackColor=Color.White};
        readonly Button stop=Btn("Стоп");
        int number;
        readonly System.Windows.Forms.Timer clock=new(){Interval=1000};
        readonly System.Diagnostics.Stopwatch elapsed=new();
        void Tick()=>title.Text="●  На живо   "+elapsed.Elapsed.ToString(@"mm\:ss");
        public TestView(Action close,Action cancel){
            clock.Tick+=(_,_)=>Tick();
            Dock=DockStyle.Fill;Padding=new(16);BackColor=Color.White;
            var header=new Panel{Dock=DockStyle.Top,Height=44};
            var dismiss=Btn("×");dismiss.Width=40;dismiss.Dock=DockStyle.Right;dismiss.AccessibleName="Скрий тестовете";
            dismiss.Click+=(_,_)=>close();
            stop.Dock=DockStyle.Right;stop.Width=74;stop.ForeColor=Color.Firebrick;stop.Click+=(_,_)=>cancel();
            header.Controls.AddRange([title,stop,dismiss]);
            var caption=new Label{Dock=DockStyle.Bottom,Height=44,TextAlign=ContentAlignment.MiddleLeft,Font=F(14,true),ForeColor=muted,Text="Действия и проверки"};
            Controls.AddRange([preview,caption,history,action,header]);
            Resize+=(_,_)=>history.Height=Math.Clamp(Height/3,85,275);
        }
        public void UpdateStep(TestEvent item){
            stop.Visible=!item.End;
            if(item.End){
                clock.Stop();elapsed.Stop();
                title.Text="Край   "+elapsed.Elapsed.ToString(@"mm\:ss");
            }else if(!clock.Enabled){
                elapsed.Restart();clock.Start();Tick();
            }
            title.ForeColor=item.End?ink:Color.Teal;
            var color=item.Passed==true?Color.Teal:item.Passed==false?Color.Firebrick:ink;
            action.ForeColor=color;action.Text=item.Text;
            if(item.Image!=null){
                using var ms=new MemoryStream(item.Image);
                using var image=Image.FromStream(ms);
                var old=preview.Image;preview.Image=new Bitmap(image);old?.Dispose();
            }
            history.SelectionStart=history.TextLength;
            history.SelectionColor=color;
            history.AppendText($"{++number:00}   "+(item.Passed==true?"✓ ":item.Passed==false?"× ":"")+item.Text+"\n");
            history.ScrollToCaret();
        }
        protected override void Dispose(bool disposing){
            if(disposing){clock.Dispose();var image=preview.Image;preview.Image=null;image?.Dispose();}
            base.Dispose(disposing);
        }
    }
    TestView? testView;
    bool restoreSide,hiddenTests;
    void CloseTests(){
        hiddenTests=true;
        if(testView==null)return;
        testView.Dispose();testView=null;
        if(browserForm!=null)browserForm.Visible=true;
        Side(restoreSide&&browserForm!=null);
    }
    Action<TestEvent> TestFeed(){
        var task=active;
        return item=>{
            if(IsDisposed||Disposing||!IsHandleCreated)return;
            try{BeginInvoke((Action)(()=>{
                if(IsDisposed||hiddenTests||task!=active&&(!item.End||active!=null))return;
                if(testView==null){
                    if(item.End)return;
                    restoreSide=!split.Panel2Collapsed;
                    if(browserForm!=null)browserForm.Visible=false;
                    Side(true);
                    testView=new TestView(CloseTests,()=>active?.Cancel());
                    split.Panel2.Controls.Add(testView);testView.BringToFront();
                }
                testView.UpdateStep(item);
            }));}catch(InvalidOperationException)when(IsDisposed||Disposing){}
        };
    }

    static partial class WindowTests {
        public static async Task<TestResult> Run(string exe,string goal,CancellationToken cancel,TestSession session,string key){
            try{
                var result=await RunCase(exe,goal,cancel,session,key);
                session.Live?.Invoke(new(result.Summary,null,result.Passed,true));
                return result;
            }catch(Exception e){
                session.Live?.Invoke(new(cancel.IsCancellationRequested?"Спряно":e is NoCoverage?e.Message:"Проверката е прекъсната",null,false,true));
                throw;
            }
        }
        static async Task ShowStep(TestSession session,nint window,Func<nint,bool> own,string label,CancellationToken ct){
            if(session.Live==null)return;
            ct.ThrowIfCancellationRequested();
            byte[]? frame=null;
            if(!session.SkipFrames&&own(window)&&GetClientRect(window,out var rect)){
                try{
                    frame=await Task.Run(()=>SnapshotWindow(window,rect.Right,rect.Bottom,own),ct)
                        .WaitAsync(TimeSpan.FromMilliseconds(850),ct);
                }catch(Exception e)when(e is TimeoutException or System.Runtime.InteropServices.ExternalException or ArgumentException or IOException){
                    session.SkipFrames=true;
                }
            }
            session.Live(new(label,frame));
            await Task.Delay(95,ct);
        }
    }
}
