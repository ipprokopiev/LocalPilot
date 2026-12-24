partial class Pilot {
    void ShowLearning(){
        using var form=new Form{Text="LocalPilot · Памет",Icon=Icon,StartPosition=FormStartPosition.CenterParent,
            ClientSize=new Size(714,496),MinimumSize=new Size(650,450),BackColor=Color.White,Font=F(15),ShowInTaskbar=false,Padding=new Padding(24)};
        var title=new Label{Dock=DockStyle.Top,Height=46,Text="Памет за поправки",ForeColor=ink,Font=F(23,true)};
        var option=new CheckBox{Dock=DockStyle.Top,Height=36,Checked=Learning.Enabled,Enabled=active==null,
            Text="Запомняй и използвай проверените поправки за EXE",ForeColor=ink};
        var description=new Label{Dock=DockStyle.Top,Height=72,ForeColor=muted,
            Text="Пазя до 256 записа локално, криптирани за твоя Windows профил. Може да включват части от кода. При същата задача и грешка проверявам поправката отново."};
        var count=new Label{Dock=DockStyle.Top,Height=36,ForeColor=Color.Teal,Font=F(15,true)};
        var list=new ListView{Dock=DockStyle.Fill,View=View.Details,FullRowSelect=true,GridLines=false,BorderStyle=BorderStyle.None,ForeColor=ink};
        list.Columns.Add("Последна проверка",175);list.Columns.Add("Проблем",185);list.Columns.Add("Резултат",198);list.Columns.Add("Пъти",65);
        var bar=new Panel{Dock=DockStyle.Bottom,Height=48};
        var erase=Btn("Изчисти паметта");erase.ForeColor=Color.Firebrick;erase.Dock=DockStyle.Left;
        var close=Btn("Затвори");close.Dock=DockStyle.Right;close.DialogResult=DialogResult.OK;
        bar.Controls.AddRange([erase,close]);form.CancelButton=close;
        form.Controls.AddRange([list,bar,count,description,option,title]);
        void RefreshList(){
            list.Items.Clear();
            erase.Enabled=active==null&&File.Exists(Learning.Store);
            try{
                var rows=Learning.Summary();
                count.Text=$"Успешни {rows.Count(x=>x.Success)}    ·    Неуспешни {rows.Count(x=>!x.Success)}    ·    С тестове {rows.Count(x=>x.Tested)}";
                foreach(var r in rows)list.Items.Add(new ListViewItem(new[]{r.When.ToLocalTime().ToString("dd.MM.yyyy  HH:mm"),
                    r.Issue,!r.Success?"Регресия":r.Tested?"Тестове":"Компилация",r.Uses.ToString()}){ForeColor=r.Success?ink:Color.Firebrick});
            }catch(Exception){count.Text="Не мога да прочета паметта за този профил.";}
        }
        option.Click+=(_,_)=>{
            try{
                if(option.Checked)File.Delete(Learning.Off);
                else File.WriteAllText(Learning.Off,"off");
            }catch(Exception e){option.Checked=Learning.Enabled;Inform(e.Message,true);}
        };
        erase.Click+=(_,_)=>{
            if(!AskUser(Notice.Replace,"Да изчистя ли паметта?","Ще премахна научените поправки и статистиката за тях. Проектите и чатовете остават.","Изчисти","Памет за поправки"))return;
            try{File.Delete(Learning.Store);RefreshList();}catch(Exception e){Inform(e.Message,true);}
        };
        RefreshList();form.ShowDialog(this);
    }
}
