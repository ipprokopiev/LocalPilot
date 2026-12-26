partial class Pilot {
    async Task<List<DemoStep>> CaptureDemo(Form parent,DesktopTarget target,int capacity){
        if(capacity<=0)throw BadChange("Достигнати са 60 стъпки.");
        using var panel=new Sheet{Text="Запис на демонстрация",Icon=Icon,ClientSize=new(460,172),TopMost=true,StartPosition=FormStartPosition.Manual};
        var area=Screen.FromHandle(target.Handle).WorkingArea;
        panel.Location=new Point(area.Right-panel.Width-18,area.Bottom-panel.Height-18);
        var title=new Label{Text="Подготвям записа…",Font=F(17,true),ForeColor=Color.Firebrick,Bounds=new(18,12,426,28),AutoEllipsis=true,UseMnemonic=false};
        var last=new Label{Text="Щракни върху бутон или отметка в избрания прозорец.",Font=F(14),ForeColor=ink,Bounds=new(18,45,423,54),UseMnemonic=false,AutoEllipsis=true};
        var stop=Btn("Готово");stop.SetBounds(315,112,125,41);stop.BackColor=blue;stop.ForeColor=Color.White;stop.DialogResult=DialogResult.OK;
        var cancel=Btn("Откажи");cancel.SetBounds(197,112,110,41);cancel.DialogResult=DialogResult.Cancel;
        var note=new Label{Text="Отказ · Ctrl + Alt + F8",ForeColor=muted,Bounds=new(18,122,175,27),Font=F(14)};
        panel.Controls.AddRange([title,last,note,cancel,stop]);panel.CancelButton=cancel;
        var steps=new List<DemoStep>();
        var hwnd=Handle;
        if(!RegisterHotKey(hwnd,PanicKey,0x4003,(uint)Keys.F8))throw BadChange("Ctrl + Alt + F8 е заето.");
        using var stopWatch=new CancellationTokenSource();
        var ct=stopWatch.Token;
        desktopDialog=panel;desktopStatus="Запис на демонстрация";
        Task? watcher=null;Exception? failure=null;
        using var clock=new System.Windows.Forms.Timer{Interval=300};
        try{
            void Update(Action fn){
                if(ct.IsCancellationRequested||panel.IsDisposed)return;
                try{panel.BeginInvoke((Action)(()=>{if(!ct.IsCancellationRequested&&!panel.IsDisposed)fn();}));}catch(InvalidOperationException){}
            }
            var since=DateTime.UtcNow;
            clock.Tick+=(_,_)=>{
                if(panel.IsDisposed)return;
                if((DateTime.UtcNow-since).TotalMinutes>=10||steps.Count>=capacity){panel.DialogResult=DialogResult.OK;return;}
                try{WindowTests.CheckTarget(target,ct);}
                catch(Exception){panel.DialogResult=DialogResult.OK;return;}
                title.Text=(WindowTests.DemoFocused(target)?"●  Запис":"Ⅱ  Пауза")+" · "+steps.Count+" стъпки · "+target.Title;
            };
            panel.Shown+=async(_,_)=>{
                try{
                    watcher=WindowTests.RecordDemo(target,step=>Update(()=>{
                        if(steps.Count>=capacity)return;
                        steps.Add(step);last.Text=steps.Count+". "+step;
                    }),()=>Update(()=>clock.Start()),ct,msg=>Update(()=>last.Text=msg));
                    try{await WindowTests.Manage(target,PcOp.Focus,ct);}catch(IOException){Update(()=>last.Text="Активирай избрания прозорец, за да започнеш.");}
                    await watcher;
                }catch(Exception e)when(!ct.IsCancellationRequested){failure=e;Update(()=>panel.DialogResult=DialogResult.Cancel);}
                catch(Exception)when(ct.IsCancellationRequested){}
            };
            var accepted=panel.ShowDialog(parent)==DialogResult.OK;
            if(failure!=null)throw failure;
            return accepted?steps:[];
        }finally{
            clock.Stop();stopWatch.Cancel();desktopDialog=null;desktopStatus=null;UnregisterHotKey(hwnd,PanicKey);
            if(watcher!=null)try{await watcher.WaitAsync(TimeSpan.FromSeconds(2));}catch(Exception){}
        }
    }

    async Task PlayDemo(DemoRecipe recipe,DesktopTarget target,int repeats,int delay){
        if(active!=null||Observing)return;
        CheckDemo(recipe);
        if(repeats is <1 or >10||delay is <300 or >5000||recipe.Steps.Count*repeats>120)throw BadChange("Избери до 120 действия общо.");
        if(!string.Equals(DemoProgram(target),recipe.Program,StringComparison.OrdinalIgnoreCase))throw BadChange("Избраната програма не съвпада със записа.");
        var preview=recipe.Program+"\n\n"+string.Join("\n",recipe.Steps.Select((s,i)=>(i+1)+". "+s));
        if(!AskUser(Notice.Access,"Да повторя ли демонстрацията?",$"Повторения · {repeats}   Общо действия · {recipe.Steps.Count*repeats}\nПровери целевия прозорец и стъпките. Ctrl + Alt + F8 спира изпълнението.","Изпълни",target.Title,preview))return;
        var hwnd=Handle;
        if(!RegisterHotKey(hwnd,PanicKey,0x4003,(uint)Keys.F8))throw BadChange("Ctrl + Alt + F8 е заето.");
        active=new CancellationTokenSource(TimeSpan.FromMinutes(15));var ct=active.Token;
        desktopStatus="Повтарям демонстрация";
        Control[] controls=[skillsKey,pilotWeb,web,strip,keysAttach,removePhoto,agent,model,folder,reset,reload];
        var previous=controls.Select(c=>c.Enabled).ToArray();
        foreach(var c in controls)c.Enabled=false;
        send.Text="Стоп";
        string key=Guid.NewGuid().ToString("N"),question="/demo "+recipe.Name;
        var rows=recipe.Steps.Select((s,i)=>new PlanRow("demo"+i,s.ToString())).ToList();
        string caption="Спряно",message="";int done=0,index=0;
        void Draw(int pass){
            status.Text=$"Повторение {pass}/{repeats} · {index+1}/{rows.Count} · Ctrl + Alt + F8 спира";
            Post(new{kind="plan",key,code=false,plan=new Snapshot(rows.ToList(),"В процес",status.Text),done=false});
        }
        try{
            Say("ТИ",question);
            await WindowTests.Manage(target,PcOp.Focus,ct);
            for(int pass=1;pass<=repeats;pass++){
                for(int j=0;j<rows.Count;j++)rows[j]=rows[j] with{State="todo"};
                for(index=0;index<recipe.Steps.Count;index++){
                    ct.ThrowIfCancellationRequested();
                    var step=recipe.Steps[index];
                    rows[index]=rows[index] with{State="active"};Draw(pass);
                    if(!WindowTests.DemoFocused(target))throw BadChange("Сменен е активният прозорец.");
                    string value="";
                    if(step.Op==PcOp.Fill){
                        await WindowTests.DemoMatch(target,step,ct);
                        value=InputWindowsText(ct);await WindowTests.Manage(target,PcOp.Focus,ct);
                    }
                    await WindowTests.DemoAction(target,step,value,ct);
                    done++;rows[index]=rows[index] with{State="ok"};Draw(pass);
                    if(done<repeats*rows.Count)await Task.Delay(delay,ct);
                }
            }
            caption="Готово";message="Подадени действия · "+done+". Провери крайния резултат в приложението.";
        }catch(Exception e){
            bool stopped=e is OperationCanceledException;
            if(index<rows.Count&&rows[index].State!="ok")rows[index]=rows[index] with{State=stopped?"stop":"fail"};
            message=(stopped?"Спряно от потребителя или по време.":e.Message)+" Завършени стъпки · "+done+". Не повтарям автоматично.";
        }finally{
            desktopStatus=null;UnregisterHotKey(hwnd,PanicKey);active.Dispose();active=null;
            if(!IsDisposed){
                for(int i=0;i<controls.Length;i++)controls[i].Enabled=previous[i];
                send.Text="Изпрати ↑";status.Text="Демонстрация · "+caption;
                var snapshot=new Snapshot(rows,caption,"Действия · "+done+" от "+rows.Count*repeats);
                Post(new{kind="plan",key,code=false,plan=snapshot,done=true});Say("LocalPilot",message);
                history.Add(new("user",question,KnowledgeOnly:true));history.Add(new("assistant",message,snapshot,KnowledgeOnly:true));Persist();
            }
        }
    }
}
