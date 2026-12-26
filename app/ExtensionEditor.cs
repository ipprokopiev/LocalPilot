partial class Pilot {
    static Button ShelfButton(Form form,string text,int x,int y,int width,bool primary=false){
        var b=Btn(text);b.SetBounds(x,y,width,39);
        if(primary){b.ForeColor=Color.White;b.BackColor=Color.FromArgb(95,70,211);}
        form.Controls.Add(b);return b;
    }
    static Label ShelfLabel(Form form,string text,int x,int y,int width,int h=26,int size=14){
        var l=new Label{Text=text,UseMnemonic=false,Bounds=new(x,y,width,h),Font=F(size,size>16),ForeColor=size>16?ink:muted,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true};
        form.Controls.Add(l);return l;
    }
    Sheet ShelfDialog(Form owner,string title,int width,int height){
        var area=Screen.FromControl(owner).WorkingArea;
        var d=new Sheet{Text=title,Icon=Icon,AutoScroll=true,ClientSize=new(Math.Min(width,area.Width-45),Math.Min(height,area.Height-45))};
        ShelfLabel(d,title,25,14,width-95,42,23);
        var close=ShelfButton(d,"×",width-62,15,37);close.DialogResult=DialogResult.Cancel;d.CancelButton=close;
        return d;
    }
    ShelfExtension? EditExtension(Form owner,ShelfExtension? old,IEnumerable<string> names,bool import=false){
        using var d=ShelfDialog(owner,import?"Преглед преди импорт":old==null?"Ново разширение":"Редактирай разширението",686,630);
        TextBox Field(string caption,string value,int x,int y,int width,int height,int limit){
            ShelfLabel(d,caption,x,y,width);
            var field=new TextBox{Text=value,Font=F(15),Multiline=height>35,AcceptsReturn=height>35,ScrollBars=height>35?ScrollBars.Vertical:ScrollBars.None,
                MaxLength=limit,AccessibleName=caption,Bounds=new(x,y+29,width,height)};
            d.Controls.Add(field);return field;
        }
        var name=Field("Име",old?.Name??"",26,71,305,32,64);
        var version=Field("Версия",old?.Version??"1.0",346,71,106,32,18);
        ShelfLabel(d,"Инструмент",466,71,193);
        var target=new ComboBox{Font=F(15),DropDownStyle=ComboBoxStyle.DropDownList,Bounds=new(466,100,193,33),AccessibleName="Инструмент"};
        target.Items.AddRange(ShelfTargets.Keys.ToArray());target.SelectedItem=old?.Target??"Чат";
        var description=Field("Описание",old?.Description??"",26,141,633,56,600);
        var instructions=Field("Инструкции",old?.Instructions??"",26,233,633,192,12000);
        ShelfLabel(d,"Например „Обобщи {{текст}} за {{аудитория}}“. Полето {{текст}} взема черновата от чата. Останалите полета се попълват при използване.",26,462,633,51);
        var info=ShelfLabel(d,import?"Импортираното разширение ще остане изключено до ръчно активиране.":"В чата ще можеш да прегледаш текста преди изпращане.",26,518,633,44);
        var enabled=new CheckBox{Text="Включено",Enabled=!import,Checked=!import&&(old?.Enabled??true),Bounds=new(26,573,183,35),ForeColor=Color.Teal,Font=F(16,true)};
        d.Controls.AddRange([enabled,target]);
        ShelfExtension? result=null;
        ShelfButton(d,"Откажи",377,570,125).DialogResult=DialogResult.Cancel;
        ShelfButton(d,import?"Импортирай":"Запази",513,570,146,true).Click+=(_,_)=>{
            try{
                var candidate=new ShelfExtension(name.Text.Trim(),version.Text.Trim(),description.Text.Trim(),(string)target.SelectedItem!,instructions.Text.Trim(),enabled.Checked&&!import);
                CheckExtension(candidate);
                if(names.Contains(candidate.Name,StringComparer.OrdinalIgnoreCase))throw BadChange("Това име вече се използва. Избери друго.");
                result=candidate;d.DialogResult=DialogResult.OK;
            }catch(Exception e){info.ForeColor=Color.Firebrick;info.Text=e.Message;}
        };
        return d.ShowDialog(owner)==DialogResult.OK?result:null;
    }
    string? FillExtension(Form owner,ShelfExtension ext,string draft){
        var fields=ShelfFields(ext.Instructions);
        var values=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        if(fields.Length==0)return ComposeExtension(ext,values,draft);
        using var d=ShelfDialog(owner,"Попълни · "+ext.Name,641,546);
        ShelfLabel(d,"Инструмент · "+ext.Target+"   /   Ще видиш готовия текст в чата преди изпращане.",25,62,590,39);
        var panel=new Panel{Bounds=new(25,114,590,294),AutoScroll=true};d.Controls.Add(panel);
        var inputs=new Dictionary<string,TextBox>();
        int y=0;
        foreach(var key in fields){
            var field=new TextBox{Bounds=new(0,y+27,554,75),Font=F(15),MaxLength=200000,Multiline=true,ScrollBars=ScrollBars.Vertical,
                Text=key.Equals("текст",StringComparison.OrdinalIgnoreCase)?draft:"",AccessibleName=key};
            panel.Controls.AddRange([new Label{Text=key,Bounds=new(0,y,554,24),Font=F(15,true),ForeColor=ink},field]);
            inputs[key]=field;y+=114;
        }
        var note=ShelfLabel(d,"Въведените стойности не се записват в разширението.",25,420,590,44);
        string? result=null;
        ShelfButton(d,"Откажи",309,484,121).DialogResult=DialogResult.Cancel;
        ShelfButton(d,"Към чата",441,484,174,true).Click+=(_,_)=>{
            try{
                foreach(var (key,field) in inputs)values[key]=field.Text;
                result=ComposeExtension(ext,values,draft);d.DialogResult=DialogResult.OK;
            }catch(Exception e){note.ForeColor=Color.Firebrick;note.Text=e.Message;}
        };
        return d.ShowDialog(owner)==DialogResult.OK?result:null;
    }
}
