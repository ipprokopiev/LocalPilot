partial class Pilot {
    async Task ShowDemos(string requested=""){
        if(active!=null)return;
        if(Observing){Say("LocalPilot","Записът и изпълнението на демонстрации са изключени в режим „Наблюдение“.");return;}
        List<DemoRecipe> recipes;
        try{recipes=ReadDemos();}catch(Exception e){Inform(e.Message,true);return;}
        using var d=new Sheet{Text="Демонстрации",Icon=Icon,ClientSize=new(790,Math.Min(643,Screen.FromControl(this).WorkingArea.Height-45)),AutoScroll=true};
        Label LabelAt(string text,int x,int y,int w,int h=25,bool title=false){
            var l=new Label{Text=text,UseMnemonic=false,Bounds=new(x,y,w,h),ForeColor=title?ink:muted,Font=F(title?23:14,title),TextAlign=ContentAlignment.MiddleLeft};
            d.Controls.Add(l);return l;
        }
        Button KeyAt(string label,int x,int y,int w){
            var b=Btn(label);b.SetBounds(x,y,w,40);d.Controls.Add(b);return b;
        }
        LabelAt("Демонстрации",24,15,440,40,true);
        var close=KeyAt("×",723,14,40);close.DialogResult=DialogResult.Cancel;d.CancelButton=close;
        LabelAt("Покажи стъпките в един прозорец. Действията при запис са реални. Записват се имена на елементи, без клавиши, стойности на полета или снимки.",24,60,727,53);
        LabelAt("Запазени",24,120,190);LabelAt("Име на демонстрацията",247,120,465);
        var list=new ListBox{Bounds=new(24,151,205,303),IntegralHeight=false,Font=F(16),BackColor=soft,ForeColor=ink,BorderStyle=BorderStyle.None,HorizontalScrollbar=true};
        var name=new TextBox{Bounds=new(247,151,511,32),Font=F(16),MaxLength=64,AccessibleName="Име на демонстрацията"};
        var windows=new ComboBox{Bounds=new(247,216,457,34),Font=F(15),DropDownStyle=ComboBoxStyle.DropDownList,DropDownWidth=580,AccessibleName="Целеви прозорец"};
        var refresh=KeyAt("↻",711,210,47);
        LabelAt("Целеви прозорец",247,187,445);
        var start=KeyAt("●  Запис",247,260,124);start.ForeColor=Color.Firebrick;start.BackColor=Color.FromArgb(255,235,235);
        var manual=KeyAt("＋ Стъпка",378,260,127);
        var up=KeyAt("↑",513,260,44);var down=KeyAt("↓",563,260,44);var drop=KeyAt("Махни стъпка",614,260,144);
        var steps=new ListBox{Bounds=new(247,311,511,143),IntegralHeight=false,HorizontalScrollbar=true,Font=F(15),ForeColor=ink,BackColor=soft,BorderStyle=BorderStyle.None};
        var add=KeyAt("Нова",24,465,94);var delete=KeyAt("Изтрий",124,465,105);delete.ForeColor=Color.Firebrick;
        LabelAt("Повторения",247,468,94);LabelAt("Пауза между стъпките (ms)",445,468,204);
        var repeats=new NumericUpDown{Minimum=1,Maximum=10,Value=1,Bounds=new(345,468,73,30)};
        var delay=new NumericUpDown{Minimum=300,Maximum=5000,Increment=100,Value=600,Bounds=new(656,468,102,30)};
        var state=LabelAt("",24,515,735,55);
        var saveRecipe=KeyAt("Запази",425,580,144);var run=KeyAt("▶  Изпълни",578,580,180);run.BackColor=Color.Teal;run.ForeColor=Color.White;
        LabelAt("Аварийно спиране · Ctrl + Alt + F8",24,582,379,35);
        d.Controls.AddRange([list,name,windows,steps,repeats,delay]);
        string program="";bool busy=false;
        DemoRecipe? selected=null;DesktopTarget? target=null;
        var draft=new List<DemoStep>();
        void Buttons(){
            int i=steps.SelectedIndex;
            up.Enabled=i>0;down.Enabled=i>=0&&i<steps.Items.Count-1;drop.Enabled=i>=0;
            saveRecipe.Enabled=draft.Count>0;run.Enabled=draft.Count>0&&windows.SelectedItem!=null;
            start.Enabled=manual.Enabled=windows.SelectedItem!=null&&draft.Count<60;delete.Enabled=list.SelectedIndex>=0;
        }
        void Steps(int index=-1){
            steps.Items.Clear();steps.Items.AddRange(draft.ToArray());steps.SelectedIndex=index;Buttons();
        }
        void Targets(){
            var previous=windows.SelectedItem as DesktopTarget;windows.Items.Clear();
            foreach(var t in WindowTests.Targets(true)){
                try{if(program==""||string.Equals(DemoProgram(t),program,StringComparison.OrdinalIgnoreCase))windows.Items.Add(t);}
                catch(Exception){}
            }
            if(previous!=null&&windows.Items.Contains(previous))windows.SelectedItem=previous;
            else windows.SelectedIndex=windows.Items.Count==1?0:-1;
            Buttons();
        }
        void Load(){
            var item=list.SelectedItem as DemoRecipe;name.Text=item?.Name??"";
            program=item?.Program??"";draft=item?.Steps.ToList()??[];repeats.Value=1;
            Targets();Steps();state.Text=program==""?"Избери отворен прозорец и натисни „Запис“. „＋ Стъпка“ добавя действие или празно поле за попълване.":"Програма · "+program;
        }
        void Draw(int i){
            list.Items.Clear();list.Items.AddRange(recipes.ToArray());list.SelectedIndex=i;Load();
        }
        void Move(int offset){
            int i=steps.SelectedIndex;if(i<0)return;
            var step=draft[i];draft.RemoveAt(i);
            if(offset!=0)draft.Insert(i+offset,step);
            Steps(Math.Min(i+offset,draft.Count-1));
        }
        DesktopTarget Verify(){
            var t=windows.SelectedItem as DesktopTarget??throw BadChange("Избери прозорец.");
            string app=DemoProgram(t);
            if(program!=""&&!string.Equals(app,program,StringComparison.OrdinalIgnoreCase))throw BadChange("Избери същата програма.");
            return t;
        }
        DemoRecipe Recipe(){
            var item=new DemoRecipe(name.Text.Trim(),program,draft.ToList());CheckDemo(item);return item;
        }
        async Task AddSteps(bool record){
            if(busy)return;
            busy=true;
            var fields=d.Controls.Cast<Control>().ToArray();
            var enabled=fields.Select(c=>c.Enabled).ToArray();
            try{
                var t=Verify();string app=DemoProgram(t);
                foreach(var field in fields)field.Enabled=false;
                if(record){
                    var found=await CaptureDemo(d,t,60-draft.Count);
                    draft.AddRange(found);
                    state.Text=found.Count==0?"Няма добавени стъпки. Използвай „＋ Стъпка“ за ръчно добавяне.":"Добавени стъпки · "+found.Count+". Провери списъка и запази записа.";
                }else{
                    var items=await WindowTests.ControlsFor(t,default);
                    var choices=new List<DemoStep>();
                    foreach(var item in items.Where(e=>e.Tabs==0&&DemoSafe(e.Name)))
                        foreach(var op in new[]{PcOp.Press,PcOp.Select,PcOp.Check,PcOp.Uncheck,PcOp.Fill})
                            if(WindowTests.Suitable(item,op))choices.Add(WindowTests.DemoFromItem(item,op));
                    var step=ChooseWindowsItem("Добави стъпка","Текстът за празно поле се въвежда при всяко изпълнение.",choices,default);
                    draft.Add(step);state.Text="Добавено · "+step;
                }
                if(draft.Count>0){program=app;Targets();}
            }catch(OperationCanceledException){}
            catch(Exception e){state.Text=e.Message;}
            finally{
                busy=false;
                for(int i=0;i<fields.Length;i++)fields[i].Enabled=enabled[i];
                Steps(draft.Count-1);
            }
        }
        d.FormClosing+=(_,e)=>{if(busy)e.Cancel=true;};
        list.SelectedIndexChanged+=(_,_)=>Load();steps.SelectedIndexChanged+=(_,_)=>Buttons();windows.SelectedIndexChanged+=(_,_)=>Buttons();
        add.Click+=(_,_)=>{list.ClearSelected();Load();name.Focus();};
        start.Click+=async(_,_)=>await AddSteps(true);manual.Click+=async(_,_)=>await AddSteps(false);
        refresh.Click+=(_,_)=>Targets();up.Click+=(_,_)=>Move(-1);down.Click+=(_,_)=>Move(1);drop.Click+=(_,_)=>Move(0);
        saveRecipe.Click+=(_,_)=>{
            try{
                var next=recipes.ToList();var item=Recipe();int index=list.SelectedIndex;
                if(index<0){index=next.Count;next.Add(item);}else next[index]=item;
                SaveDemos(next);recipes=next;Draw(index);state.Text="Запазено локално · /demo "+item.Name;
            }catch(Exception e){state.Text=e.Message;}
        };
        delete.Click+=(_,_)=>{
            if(list.SelectedIndex<0)return;
            using var confirm=DialogView(Notice.Replace,"Да изтрия ли записа?","Премахва се само демонстрацията.","Изтрий",recipes[list.SelectedIndex].Name);
            if(confirm.ShowDialog(d)!=DialogResult.OK)return;
            try{var next=recipes.ToList();next.RemoveAt(list.SelectedIndex);SaveDemos(next);recipes=next;Draw(-1);}
            catch(Exception e){state.Text=e.Message;}
        };
        run.Click+=(_,_)=>{
            try{selected=Recipe();target=Verify();d.DialogResult=DialogResult.OK;}
            catch(Exception e){state.Text=e.Message;}
        };
        int index=recipes.FindIndex(r=>r.Name.Equals(requested,StringComparison.OrdinalIgnoreCase));Draw(index);
        if(index<0)name.Text=requested;
        if(d.ShowDialog(this)!=DialogResult.OK||selected==null||target==null)return;
        try{await PlayDemo(selected,target,(int)repeats.Value,(int)delay.Value);}
        catch(Exception e){Inform(e.Message,true);}
    }
}
