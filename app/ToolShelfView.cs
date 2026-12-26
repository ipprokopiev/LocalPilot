using System.Text.Json;

partial class Pilot {
    static ShelfState ChangeExtension(ShelfState state,ShelfExtension? old,ShelfExtension? next){
        var items=state.Extensions.ToList();
        if(old!=null&&!items.Remove(old))throw BadChange("Липсва старото разширение.");
        if(next!=null)items.Add(next);
        List<string> Update(List<string> source)=>old==null?source:source.Select(k=>k==ExtensionId(old.Name)?next==null?"":ExtensionId(next.Name):k).Where(k=>k!="").Distinct().ToList();
        var result=new ShelfState(items,Update(state.Favorites),Update(state.Recent));
        CheckShelf(result);return result;
    }
    bool ShelfUse(Form owner,ShelfEntry entry,ShelfState state){
        if(!entry.Enabled||active!=null)return false;
        string? value;
        if(entry.Extension!=null)value=FillExtension(owner,entry.Extension,input.Text);
        else if(entry.Group=="Демонстрации"){
            if(input.TextLength!=0)throw BadChange("Първо запази черновата в чата или отвори демонстрацията през „Управление“.");
            value=entry.Prefix;
        }else if(entry.Group=="Умения")
            value=entry.Prefix+System.Text.RegularExpressions.Regex.Replace(input.Text,@"(?i)^(?:/skill\s+|\$)[\p{L}0-9_-]+\s*","");
        else{
            var prefix=entry.Prefix;
            if(input.TextLength!=0&&!char.IsWhiteSpace(prefix[^1]))prefix+=" ";
            value=input.Text.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)?input.Text:prefix+input.Text;
        }
        if(value==null)return false;
        if(value.Length>input.MaxLength)throw BadChange("Текстът надвишава размера на полето за чат.");
        StoreShelf(state with{Recent=state.Recent.Prepend(entry.Id).Distinct().Take(20).ToList()});
        input.Text=value;input.SelectionStart=input.TextLength;
        status.Text="Прегледай задачата и натисни Enter.";
        return true;
    }
    void ShowShelf(string query=""){
        if(active!=null)return;
        ShelfState state;
        try{state=ReadShelf();}catch(Exception e){Inform(e.Message,true);return;}
        using var d=ShelfDialog(this,"Библиотека",892,676);
        var create=ShelfButton(d,"＋ Разширение",415,16,153,true);
        var import=ShelfButton(d,"Импорт",577,16,104);
        var skill=ShelfButton(d,"Умения",691,16,107);
        var search=new TextBox{Font=F(16),PlaceholderText="Търси по име, команда или описание",Text=query,Bounds=new(26,79,505,32),AccessibleName="Търси в библиотеката"};
        var group=new ComboBox{Font=F(16),DropDownStyle=ComboBoxStyle.DropDownList,Bounds=new(548,79,200,32),AccessibleName="Категория"};
        group.Items.AddRange(["Всички","Любими","Последни","Инструменти","Умения","Разширения","MCP","Демонстрации"]);group.SelectedIndex=0;
        var stars=ShelfButton(d,"☆ Любими",757,72,109);
        var list=new ListBox{IntegralHeight=false,BorderStyle=BorderStyle.None,Font=F(16),BackColor=Color.White,DrawMode=DrawMode.OwnerDrawFixed,
            ItemHeight=56,Bounds=new(24,138,370,449),AccessibleName="Списък с инструменти"};
        var card=new Surface{Bounds=new(409,138,456,449),Tint=Color.FromArgb(246,247,252)};
        var category=new Label{BackColor=card.Tint,Bounds=new(21,18,332,26),ForeColor=Color.FromArgb(95,70,211),Font=F(14,true),AutoEllipsis=true};
        var title=new Label{BackColor=card.Tint,Bounds=new(20,54,416,58),ForeColor=ink,Font=F(21,true),AutoEllipsis=true,UseMnemonic=false};
        var text=new RichTextBox{Bounds=new(23,118,410,218),BackColor=card.Tint,ReadOnly=true,DetectUrls=false,Font=F(15),ForeColor=ink,BorderStyle=BorderStyle.None};
        var star=Btn("☆");star.Font=F(24);star.SetBounds(384,11,52,40);star.AccessibleName="Любимо";
        var manage=Btn("Управление");manage.SetBounds(19,351,150,38);
        var export=Btn("Експорт");export.SetBounds(177,351,116,38);
        var remove=Btn("Изтрий");remove.SetBounds(301,351,135,38);remove.ForeColor=Color.Firebrick;
        var use=Btn("Към чата");use.SetBounds(19,397,417,41);use.ForeColor=Color.White;use.BackColor=Color.FromArgb(95,70,211);
        card.Controls.AddRange([category,title,text,star,manage,export,remove,use]);
        d.Controls.AddRange([search,group,list,card]);
        var info=ShelfLabel(d,"",25,599,567,61);
        var servers=ShelfButton(d,"MCP сървъри",603,611,134);
        var refresh=ShelfButton(d,"Обнови",747,611,118);
        List<ShelfEntry> items=[];
        string warning="";
        ShelfEntry? Selected()=>list.SelectedItem as ShelfEntry;
        list.DrawItem+=(_,e)=>{
            if(e.Index<0||e.Index>=list.Items.Count||list.Items[e.Index] is not ShelfEntry item)return;
            bool chosen=e.State.HasFlag(DrawItemState.Selected);
            var rect=e.Bounds;
            using var brush=new SolidBrush(chosen?Color.FromArgb(238,234,255):Color.White);
            e.Graphics.FillRoundedRectangle(brush,new Rectangle(1,rect.Top+1,rect.Width-4,rect.Height-2),new Size(15,15));
            var flags=TextFormatFlags.NoPrefix|TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine;
            using var font=F(13);
            string label=item.Group+(item.Enabled?"":" · изключено");
            TextRenderer.DrawText(e.Graphics,item.Title,list.Font,new Rectangle(11,rect.Y+5,rect.Width-51,25),chosen?Color.FromArgb(83,51,190):ink,flags);
            TextRenderer.DrawText(e.Graphics,label,font,new Rectangle(12,rect.Y+30,rect.Width-54,20),muted,flags);
            if(state.Favorites.Contains(item.Id))TextRenderer.DrawText(e.Graphics,"★",list.Font,new Point(rect.Right-34,rect.Y+16),Color.DarkGoldenrod);
        };
        void Display(){
            var x=Selected();bool custom=x?.Extension!=null;
            title.Text=x?.Title??"Няма съвпадения";
            category.Text=x==null?"Библиотека":x.Group+(x.Enabled?"":"  ·  Изключено");
            text.Text=x==null?"Промени филтъра или добави ново разширение.":x.Details.Trim()+(custom?"":"\n\nКоманда\n"+x.Prefix.Trim());
            star.Visible=x!=null;star.Text=x!=null&&state.Favorites.Contains(x.Id)?"★":"☆";
            star.ForeColor=star.Text=="★"?Color.DarkGoldenrod:muted;
            use.Enabled=x?.Enabled==true;
            use.Text=x?.Enabled==false?"Изключено":custom&&ShelfFields(x!.Extension!.Instructions).Length>0?"Попълни полетата":"Към чата";
            manage.Visible=x!=null&&x.Group!="Инструменти";
            manage.Text=custom?"Редактирай":"Управление";
            remove.Visible=export.Visible=custom;
        }
        void Filter(string? id=null){
            var results=ShelfFind(items,state,group.Text,search.Text.Trim()).ToList();
            list.BeginUpdate();list.Items.Clear();list.Items.AddRange(results.ToArray());
            list.SelectedIndex=results.Count==0?-1:Math.Max(0,results.FindIndex(x=>x.Id==id));list.EndUpdate();Display();
            stars.Text=group.Text=="Любими"?"★ Всички":"☆ Любими";
            info.Text=warning!=""?warning:$"Показани · {results.Count} от {items.Count}     Любими · {items.Count(x=>state.Favorites.Contains(x.Id))}\nИзборът попълва чата. Прегледай текста преди изпращане.";
        }
        void Reload(string? id=null){
            warning="";state=ReadShelf();items=ShelfItems(state,msg=>warning=msg);Filter(id);
        }
        void Safe(Action fn){try{fn();}catch(Exception e){using var warningBox=DialogView(Notice.Error,"Библиотека",e.Message,"Затвори");warningBox.ShowDialog(d);}}
        void Edit(ShelfExtension? old,ShelfExtension? incoming=null){
            var next=EditExtension(d,incoming??old,state.Extensions.Where(x=>x!=old).Select(x=>x.Name),incoming!=null);
            if(next==null)return;
            StoreShelf(ChangeExtension(state,old,next));search.Clear();group.SelectedItem="Разширения";Reload(ExtensionId(next.Name));
        }
        create.Click+=(_,_)=>Safe(()=>Edit(null));
        skill.Click+=(_,_)=>Safe(()=>{ShowSkills(d);search.Clear();group.SelectedItem="Умения";Reload();});
        servers.Click+=(_,_)=>Safe(()=>{ShowMcp(d);if(!d.IsDisposed){search.Clear();group.SelectedItem="MCP";Reload();}});
        refresh.Click+=(_,_)=>Safe(()=>Reload(Selected()?.Id));
        star.Click+=(_,_)=>Safe(()=>{
            if(Selected() is not {} x)return;
            var favorites=state.Favorites.ToList();
            if(!favorites.Remove(x.Id))favorites.Add(x.Id);
            StoreShelf(state with{Favorites=favorites});Reload(x.Id);
        });
        stars.Click+=(_,_)=>group.SelectedItem=group.Text=="Любими"?"Всички":"Любими";
        use.Click+=(_,_)=>Safe(()=>{if(Selected() is {} x&&ShelfUse(d,x,state))d.DialogResult=DialogResult.OK;});
        manage.Click+=(_,_)=>Safe(()=>{
            if(Selected() is not {} x)return;
            if(x.Extension!=null){Edit(x.Extension);return;}
            if(x.Group=="Умения")ShowSkills(d,x.Title);
            else if(x.Group=="MCP")ShowMcp(d,x.Title);
            else if(x.Group=="Демонстрации"){d.Close();BeginInvoke((Action)(async()=>await ShowDemos(x.Title)));return;}
            if(!d.IsDisposed)Reload(x.Id);
        });
        export.Click+=(_,_)=>Safe(()=>{
            if(Selected()?.Extension is not {} ext)return;
            using var picker=new SaveFileDialog{FileName="LocalPilot-extension.json",Filter="Разширение за LocalPilot|*.json",OverwritePrompt=true};
            if(picker.ShowDialog(d)!=DialogResult.OK)return;
            File.WriteAllText(picker.FileName,JsonSerializer.Serialize(ext with{Enabled=false},ShelfJson));info.Text="Експортирано · "+picker.FileName;
        });
        import.Click+=(_,_)=>Safe(()=>{
            using var picker=new OpenFileDialog{Filter="Разширение за LocalPilot|*.json|Умение · SKILL.md или ZIP|*.md;*.zip;*.txt"};
            if(picker.ShowDialog(d)!=DialogResult.OK)return;
            if(Path.GetExtension(picker.FileName).Equals(".json",StringComparison.OrdinalIgnoreCase))Edit(null,ReadExtension(picker.FileName));
            else{
                var imported=ImportSkill(picker.FileName) with{Enabled=false};
                ShowSkills(d,"",imported);search.Clear();group.SelectedItem="Умения";Reload("skill/"+imported.Name);
            }
        });
        remove.Click+=(_,_)=>Safe(()=>{
            if(Selected()?.Extension is not {} old)return;
            using var confirm=DialogView(Notice.Replace,"Да премахна ли разширението?","Ще бъде премахнато и от любимите.", "Изтрий",old.Name);
            if(confirm.ShowDialog(d)==DialogResult.OK){StoreShelf(ChangeExtension(state,old,null));Reload();}
        });
        group.SelectedIndexChanged+=(_,_)=>Filter();search.TextChanged+=(_,_)=>Filter();
        list.SelectedIndexChanged+=(_,_)=>Display();list.DoubleClick+=(_,_)=>use.PerformClick();
        search.KeyDown+=(_,e)=>{if(e.KeyCode==Keys.Down){e.SuppressKeyPress=true;list.Focus();}};
        list.KeyDown+=(_,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;use.PerformClick();}};
        d.Shown+=(_,_)=>search.Focus();Reload();
        if(d.ShowDialog(this)==DialogResult.OK){input.Focus();input.SelectionStart=input.TextLength;}
    }
}
