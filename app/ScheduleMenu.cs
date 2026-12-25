partial class Pilot {
    static T ScheduleField<T>(Control parent,T field,int x,int y,int w,int h=36)where T:Control{
        field.SetBounds(x,y,w,h);parent.Controls.Add(field);return field;
    }
    static Label ScheduleLabel(Control parent,string text,int x,int y,int w,int size=15,bool bold=false)=>
        ScheduleField(parent,new Label{Text=text,UseMnemonic=false,BackColor=Color.Transparent,AutoEllipsis=true,
            TextAlign=ContentAlignment.MiddleLeft,Font=F(size,bold),ForeColor=bold?ink:muted},x,y,w,size+12);
    static Sheet ScheduleSheet(Form owner,string title,int height){
        var d=new Sheet{Text=title,ClientSize=new(744,Math.Min(height,Screen.FromControl(owner).WorkingArea.Height-30))};
        ScheduleLabel(d,title,26,17,478,24,true);
        var close=ScheduleField(d,Btn("×"),678,17,40,38);
        close.AccessibleName="Затвори";close.DialogResult=DialogResult.Cancel;
        return d;
    }
    static ComboBox ScheduleChoice(Control p,string[] values,int x,int y,int w,int index){
        var c=ScheduleField(p,new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Font=F(16)},x,y,w);
        c.Items.AddRange(values);if(values.Length>0)c.SelectedIndex=Math.Max(0,index);
        return c;
    }
    void ShowSchedules(Form owner,string initial=""){
        using var d=ScheduleSheet(owner,"Задачи по график",644);
        var add=ScheduleField(d,Btn("+  Нова задача"),510,16,155,40);
        add.BackColor=blue;add.ForeColor=Color.White;
        ScheduleLabel(d,"Местно време   ·   Пропуснатите изпълнения се наваксват веднъж при отваряне.",27,59,690);
        var list=ScheduleField(d,new Panel{AutoScroll=true},24,102,700,d.Height-124);
        void Change(Action change){
            try{change();}
            catch(Exception e){MessageBox.Show(d,e.Message,"График",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
            RefreshList();
        }
        void RefreshList(){
            if(d.IsDisposed)return;
            var scroll=-list.AutoScrollPosition.Y;
            list.SuspendLayout();
            try{
                list.AutoScrollPosition=Point.Empty;
                while(list.Controls.Count>0)list.Controls[0].Dispose();
                int y=0;
                foreach(var item in Routines()){
                    var card=ScheduleField(list,new Surface(),0,y,675,146);y+=156;
                    bool busy=runningRoutine==item.Id;
                    ScheduleLabel(card,item.Title,16,8,425,18,true);
                    string when=busy?"В процес":item.Next==null?"Завършена":!item.Enabled?"На пауза":item.Next.Value.ToString("dd.MM.yyyy   HH:mm");
                    var stamp=ScheduleLabel(card,when,445,10,212,16,true);
                    stamp.TextAlign=ContentAlignment.MiddleRight;stamp.ForeColor=busy?blue:Color.Teal;
                    ScheduleLabel(card,routineNames[(int)item.Kind]+"   ·   "+intervals[(int)item.Repeat]+"   ·   "+(item.Background?"Чрез Windows":"При отворен LocalPilot"),16,39,645);
                    var last=VisibleHistory(item.Id).FirstOrDefault();
                    ScheduleLabel(card,last==null?"Все още няма изпълнения":$"Последно   {last.At:dd.MM.yyyy HH:mm}   ·   {last.State}   ·   {last.Result.ReplaceLineEndings(" ")}",16,65,645,14);
                    Button ActionKey(string name,int x,int width){
                        var b=ScheduleField(card,Btn(name),x,99,width,35);b.BackColor=Color.White;b.Enabled=!busy;return b;
                    }
                    var run=ActionKey(busy?"Спри":"Пусни сега",16,128);
                    run.Enabled=busy||scheduleStop==null;run.ForeColor=busy?Color.Firebrick:blue;
                    run.Click+=async(_,_)=>{if(busy)scheduleStop?.Cancel();else await StartRoutine(item.Id,true);};
                    var pause=ActionKey(item.Enabled?"Пауза":"Поднови",155,105);
                    pause.Enabled=!busy&&item.Next!=null;
                    pause.Click+=(_,_)=>Change(()=>{
                        if(!item.Enabled&&item.Repeat==Cadence.Once&&item.Start<=DateTime.Now){EditRoutine(d,item,"");return;}
                        SaveRoutine(item,item with{Enabled=!item.Enabled,Next=item.Enabled?item.Next:NextTime(item.Start,item.Repeat,DateTime.Now)});
                    });
                    ActionKey("Промени",271,111).Click+=(_,_)=>Change(()=>EditRoutine(d,item,""));
                    var history=ActionKey("История",393,126);history.Enabled=last!=null;
                    history.Click+=(_,_)=>Change(()=>ShowRunHistory(d,item));
                    var remove=ActionKey("Изтрий",552,105);remove.ForeColor=Color.Firebrick;
                    remove.Click+=(_,_)=>Change(()=>{
                        using var ask=DialogView(Notice.Replace,"Да изтрия ли задачата?","Ще се изтрие и историята на изпълненията.","Изтрий",item.Title);
                        if(ask.ShowDialog(d)==DialogResult.OK)SaveRoutine(item,null);
                    });
                }
                if(y==0){
                    ScheduleLabel(list,"Създай първата си задача",0,108,680,21,true).TextAlign=ContentAlignment.MiddleCenter;
                    ScheduleLabel(list,"Планирай напомняне, прогноза, AI заявка или анализ на документ.",0,151,680).TextAlign=ContentAlignment.MiddleCenter;
                    var first=ScheduleField(list,Btn("+  Нова задача"),250,208,180,42);first.ForeColor=blue;
                    first.Click+=(_,_)=>add.PerformClick();
                }
            }catch(Exception e){ScheduleLabel(list,e.Message,0,0,660);}
            finally{list.ResumeLayout();list.AutoScrollPosition=new Point(0,scroll);}
        }
        add.Click+=(_,_)=>Change(()=>EditRoutine(d,null,""));
        RefreshList();
        if(initial.Length>0)d.Shown+=(_,_)=>Change(()=>EditRoutine(d,null,initial));
        using var updates=new System.Windows.Forms.Timer{Interval=4000};
        DateTime LastChange()=>Directory.GetLastWriteTimeUtc(ScheduleRoot);
        var lastChange=LastChange();
        updates.Tick+=(_,_)=>{
            if(d.OwnedForms.Length!=0)return;
            var changed=LastChange();
            if(changed!=lastChange){lastChange=changed;RefreshList();}
        };
        updates.Start();
        ScheduleChanged+=RefreshList;
        try{d.ShowDialog(owner);}finally{ScheduleChanged-=RefreshList;}
    }
    static void ShowRunHistory(Form owner,Routine item){
        using var d=ScheduleSheet(owner,"История · "+item.Title,560);
        var history=VisibleHistory(item.Id);
        if(history.Count==0)return;
        var runs=ScheduleChoice(d,history.Select(h=>$"{h.At:dd.MM.yyyy HH:mm:ss}   ·   {(h.Manual?"Ръчно":"По график")}   ·   {h.State}").ToArray(),27,81,515,0);
        var copy=ScheduleField(d,Btn("Копирай"),556,76,160);
        var output=ScheduleField(d,new RichTextBox{ReadOnly=true,DetectUrls=false,BackColor=soft,BorderStyle=BorderStyle.None},27,129,689,d.Height-158);
        void UpdateOutput(){output.Text=history[runs.SelectedIndex].Result;copy.Text="Копирай";}
        runs.SelectedIndexChanged+=(_,_)=>UpdateOutput();UpdateOutput();
        copy.Click+=(_,_)=>{try{if(output.TextLength>0){Clipboard.SetText(output.Text);copy.Text="Копирано";}}catch{copy.Text="Опитай пак";}};
        d.ShowDialog(owner);
    }
    void EditRoutine(Form owner,Routine? old,string initial){
        using var d=ScheduleSheet(owner,old==null?"Нова задача":"Промяна на задача",618);
        var p=ScheduleField(d,new Panel{AutoScroll=true},26,65,702,d.Height-140);
        ScheduleLabel(p,"Име",0,0,345);ScheduleLabel(p,"Действие",369,0,306);
        var title=ScheduleField(p,new TextBox{Text=old?.Title??"",PlaceholderText="Например Сутрешна справка",MaxLength=90},1,30,348);
        var kind=ScheduleChoice(p,routineNames,369,30,306,old==null?(initial==""?0:1):(int)old.Kind);
        ScheduleLabel(p,"Начална дата",0,70,187);ScheduleLabel(p,"Час",220,70,126);ScheduleLabel(p,"Повторение",369,70,305);
        var start=old?.Start??DateTime.Now.AddMinutes(5);
        var date=ScheduleField(p,new DateTimePicker{Format=DateTimePickerFormat.Custom,CustomFormat="dd.MM.yyyy",Value=start},1,100,201);
        var hour=ScheduleField(p,new DateTimePicker{Format=DateTimePickerFormat.Custom,CustomFormat="HH:mm",ShowUpDown=true,Value=start},220,100,129);
        var period=ScheduleChoice(p,intervals,369,100,306,(int)(old?.Repeat??Cadence.Once));
        var label=ScheduleLabel(p,"",0,143,671);
        var prompt=ScheduleField(p,new TextBox{Multiline=true,MaxLength=12000,ScrollBars=ScrollBars.Vertical,Text=old?.Text??initial},1,174,674,95);
        var models=OnLan?(old?.Model is {Length:>0} saved?new[]{saved}:Array.Empty<string>()):profiles.Where(x=>x.Text&&!x.SD).Select(x=>x.Id).ToArray();
        var modelTitle=ScheduleLabel(p,"Локален модел",0,279,320);
        var selection=ScheduleChoice(p,models,1,310,323,Array.IndexOf(models,old?.Model??model.SelectedItem as string));
        if(old?.Model.Length>0&&!models.Contains(old.Model))selection.SelectedIndex=-1;
        string file=old?.File??"";
        var filename=ScheduleLabel(p,Path.GetFileName(file),347,279,330);
        var browse=ScheduleField(p,Btn("Избери документ…"),347,307,328);
        browse.Click+=(_,_)=>{
            using var picker=new OpenFileDialog{Filter="Документи и сканове|"+DocumentPatterns+";"+ScanPatterns};
            if(picker.ShowDialog(d)==DialogResult.OK){file=picker.FileName;filename.Text=Path.GetFileName(file);}
        };
        var background=ScheduleField(p,new CheckBox{Text="Изпълнявай и при затворен LocalPilot чрез Windows",Checked=old?.Background??false},0,361,670,32);
        ScheduleLabel(p,"Изисква влизане в Windows. Задачата и последните 30 резултата се пазят локално.",0,394,680,14);
        var warning=ScheduleLabel(p,"",0,426,672,14);warning.ForeColor=Color.Firebrick;
        RoutineType Kind()=>(RoutineType)kind.SelectedIndex;
        void SyncKind(){
            var k=Kind();
            selection.Visible=modelTitle.Visible=k is RoutineType.Prompt or RoutineType.Review;
            filename.Visible=browse.Visible=k is RoutineType.Review or RoutineType.Extract;
            prompt.Enabled=k!=RoutineType.Extract;
            label.Text=k switch{
                RoutineType.Weather=>"Град за прогнозата · Изпраща се към Open-Meteo",
                RoutineType.Reminder=>"Текст на напомнянето",
                RoutineType.Extract=>"Извлича текста от избрания файл при всяко изпълнение.",
                _=>"Инструкция към AI · Само текстов отговор, без управление на компютъра"
            };
            warning.Text=OnLan&&selection.Visible?"Графикът използва този компютър. Смени сървъра на локален за избор на модел.":"";
        }
        kind.SelectedIndexChanged+=(_,_)=>{if(Kind()==RoutineType.Weather)prompt.Clear();SyncKind();};SyncKind();
        var cancel=ScheduleField(d,Btn("Отказ"),423,d.Height-60,128,40);cancel.DialogResult=DialogResult.Cancel;
        var submit=ScheduleField(d,Btn("Запази"),564,d.Height-60,153,40);submit.BackColor=blue;submit.ForeColor=Color.White;
        submit.Click+=(_,_)=>{
            try{
                string name=title.Text.Trim(),text=prompt.Enabled?prompt.Text.Trim():"";
                var at=date.Value.Date.AddHours(hour.Value.Hour).AddMinutes(hour.Value.Minute);
                var repeat=(Cadence)period.SelectedIndex;
                if(name==""||prompt.Enabled&&text=="")throw new Exception("Попълни име и текст за задачата.");
                if(repeat==Cadence.Once&&at<=DateTime.Now)throw new Exception("Избери бъдещ час за еднократната задача.");
                if(selection.Visible&&selection.SelectedIndex<0)throw new Exception("Избери инсталиран текстов модел от Ollama.");
                if(browse.Visible&&(!File.Exists(file)||file.StartsWith(@"\\")))throw new Exception("Избери достъпен локален файл.");
                if(Kind()==RoutineType.Weather&&(text.Length>90||text.Contains('\n')))throw new Exception("Въведи само името на града.");
                SaveRoutine(old,new Routine(old?.Id??Guid.NewGuid(),name,Kind(),text,selection.Visible?(string)selection.SelectedItem!:"",
                    browse.Visible?file:"",repeat,at,NextTime(at,repeat,DateTime.Now),old?.Enabled!=false||old.Next==null||old.Repeat==Cadence.Once&&old.Start<=DateTime.Now,background.Checked,Guid.Empty));
                d.DialogResult=DialogResult.OK;
            }catch(Exception ex){warning.Text=ex.Message;p.ScrollControlIntoView(warning);}
        };
        d.ShowDialog(owner);
    }
}
