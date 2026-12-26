partial class Pilot {
    readonly Button skillsKey=Btn("Библиотека");
    void SkillMenu(){
        if(active!=null)return;
        var menu=new ContextMenuStrip{Font=F(15),ShowImageMargin=false};
        try{
            menu.Items.Add("Библиотека…     Ctrl + Shift + L",null,(_,_)=>ShowShelf());
            try{
                var state=ReadShelf();
                if(state.Favorites.Count!=0){
                    var pinned=ShelfItems(state,_=>{}).Where(x=>x.Enabled&&state.Favorites.Contains(x.Id)).Take(8);
                    foreach(var x in pinned){
                        var item=menu.Items.Add("★  "+x.Title.Replace("&","&&"));
                        item.Click+=(_,_)=>{try{ShelfUse(this,x,ReadShelf());input.Focus();}catch(Exception e){Inform(e.Message,true);}};
                    }
                }
            }catch(Exception){status.Text="Не успях да заредя любимите.";}
            menu.Items.Add(new ToolStripSeparator());
            foreach(var skill in ReadSkills().Where(s=>s.Enabled)){
                var item=menu.Items.Add(skill.Name);item.ToolTipText=skill.Description;
                item.Click+=(_,_)=>{
                    input.Text="$"+skill.Name+" "+System.Text.RegularExpressions.Regex.Replace(input.Text,@"(?i)^(?:/skill\s+|\$)[\p{L}0-9_-]+\s*","");
                    input.Focus();input.SelectionStart=input.TextLength;
                };
            }
            if(menu.Items.Count>0)menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Управление на умения…",null,(_,_)=>ShowSkills(this));
            menu.Closed+=(_,_)=>BeginInvoke((Action)menu.Dispose);
            menu.Show(skillsKey,0,skillsKey.Height);
        }catch(Exception e){menu.Dispose();Inform(e.Message,true);}
    }
    void ShowSkills(Form owner,string focusName="",LocalSkill? imported=null){
        if(active!=null)return;
        using var d=new Sheet{Text="Умения",Icon=Icon,ClientSize=new(775,Math.Min(680,Screen.FromControl(owner).WorkingArea.Height-35))};
        var h=d.ClientSize.Height;
        Label Caption(string text,int x,int y,int w,int size=14){
            var l=new Label{Text=text,Font=F(size,true),ForeColor=size>18?ink:muted,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true};
            l.SetBounds(x,y,w,size+14);d.Controls.Add(l);return l;
        }
        Button Key(string text,int x,int y,int w){
            var b=Btn(text);b.SetBounds(x,y,w,39);d.Controls.Add(b);return b;
        }
        void Error(string text){using var warning=DialogView(Notice.Error,"Умения",text,"Затвори");warning.ShowDialog(d);}
        List<LocalSkill> items;
        try{items=ReadSkills();}catch(Exception e){Error(e.Message);return;}
        Caption("Умения",26,15,230,25);
        var create=Key("＋ Ново",376,14,106);var import=Key("Импорт…",492,14,136);
        var close=Key("Затвори",638,14,112);close.DialogResult=DialogResult.Cancel;d.CancelButton=close;
        Caption("За чат, код и документи. При импорт прегледай инструкциите. Скриптове не се зареждат.",25,62,730);
        var list=new ListBox{BackColor=soft,BorderStyle=BorderStyle.None,Font=F(16),IntegralHeight=false,HorizontalScrollbar=true};
        list.SetBounds(25,106,213,h-206);d.Controls.Add(list);
        TextBox Field(string label,int y,int height,bool multi=false){
            Caption(label,258,y,488);
            var box=new TextBox{Font=F(16),BorderStyle=BorderStyle.FixedSingle,Multiline=multi,ScrollBars=multi?ScrollBars.Vertical:ScrollBars.None,AccessibleName=label};
            box.SetBounds(260,y+29,488,height);d.Controls.Add(box);return box;
        }
        var name=Field("Кратко име без интервали",98,31);
        var description=Field("Описание",161,52,true);
        var keys=Field("Автоматично при думи или фрази, разделени със запетая",247,31);
        var body=Field("Инструкции",311,h-442,true);body.AcceptsReturn=true;
        var enabled=new CheckBox{Text="Включено",Font=F(15,true),AutoSize=true,ForeColor=Color.Teal,Location=new(260,h-70)};
        d.Controls.Add(enabled);
        var delete=Key("Премахни",24,h-76,140);delete.ForeColor=Color.Firebrick;
        var saveSkill=Key("Запази умението",549,h-76,200);saveSkill.BackColor=blue;saveSkill.ForeColor=Color.White;
        int selected=-1;
        void Populate(LocalSkill s,int index){
            selected=index;name.Text=s.Name;description.Text=s.Description;keys.Text=s.Keywords;body.Text=s.Body.ReplaceLineEndings();
            enabled.Checked=s.Enabled;delete.Enabled=index>=0;
        }
        void RefreshList(int index){
            list.Items.Clear();
            foreach(var skill in items)list.Items.Add((skill.Enabled?"✓  ":"○  ")+skill.Name);
            list.SelectedIndex=index;
            if(index<0)Populate(new("","","",""),-1);
        }
        list.SelectedIndexChanged+=(_,_)=>{if(list.SelectedIndex>=0)Populate(items[list.SelectedIndex],list.SelectedIndex);};
        create.Click+=(_,_)=>{RefreshList(-1);name.Focus();};
        import.Click+=(_,_)=>{
            using var picker=new OpenFileDialog{Title="Избери SKILL.md или архив с едно умение",Filter="Умения|*.md;*.zip;*.txt"};
            if(picker.ShowDialog(d)!=DialogResult.OK)return;
            try{
                var skill=ImportSkill(picker.FileName);
                list.ClearSelected();Populate(skill,-1);
                body.Focus();
            }catch(Exception ex){Error(ex.Message);}
        };
        saveSkill.Click+=(_,_)=>{
            try{
                var next=new List<LocalSkill>(items);
                var skill=new LocalSkill(name.Text.Trim(),description.Text.Trim(),keys.Text.Trim(),body.Text.Trim(),enabled.Checked);
                int index=selected<0?next.Count:selected;
                if(selected<0)next.Add(skill);else next[index]=skill;
                StoreSkills(next);items=next;RefreshList(index);status.Text="Запазено умение · "+skill.Name;
            }catch(Exception ex){Error(ex.Message);}
        };
        delete.Click+=(_,_)=>{
            if(selected<0)return;
            using var ask=DialogView(Notice.Replace,"Да премахна ли умението?",items[selected].Name,"Премахни");
            if(ask.ShowDialog(d)!=DialogResult.OK)return;
            try{
                var next=new List<LocalSkill>(items);next.RemoveAt(selected);
                StoreSkills(next);items=next;RefreshList(items.Count==0?-1:0);
            }catch(Exception ex){Error(ex.Message);}
        };
        RefreshList(items.Count==0||imported!=null?-1:Math.Max(0,items.FindIndex(s=>s.Name==focusName)));
        if(imported!=null)Populate(imported,-1);
        d.ShowDialog(owner);
    }
}
