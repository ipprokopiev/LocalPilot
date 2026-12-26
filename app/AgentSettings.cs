partial class Pilot {
    void ShowAgents(){
        if(active!=null){Inform("Изчакай задачата да приключи, за да промениш екипа.");return;}
        using var form=new Form{Text="LocalPilot · Екип от AI агенти",Icon=Icon,StartPosition=FormStartPosition.CenterParent,
            AutoScroll=true,ClientSize=new Size(694,Math.Min(748,Screen.FromControl(this).WorkingArea.Height-50)),FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,
            BackColor=Color.White,Font=F(15),ShowInTaskbar=false,AutoScaleMode=AutoScaleMode.None};
        void LabelAt(string value,int y,int size,Color color,bool bold=false,int width=638){
            var label=new Label{Text=value,Font=F(size,bold),ForeColor=color,AutoEllipsis=true};
            label.SetBounds(26,y,width,size+12);form.Controls.Add(label);
        }
        LabelAt("Екип от AI агенти",18,23,ink,true,367);
        var teamButton=Btn("Разпределена работа");teamButton.SetBounds(439,11,228,40);teamButton.Click+=(_,_)=>ShowNodes(form);form.Controls.Add(teamButton);
        LabelAt("Изборът по роли важи в AUTO. При ръчен избор всички роли използват един модел.",59,14,muted);
        string[] responsibilities=["Разделя задачата и следи напредъка","Планира компоненти и намира файлове",
            "Пише и променя кода","Предлага подредба и взаимодействие","Създава функционални проверки",
            "Анализира и поправя грешки","Анализира справки от Microsoft Learn","Сверява кода и тестовете с изискванията"];
        var boxes=new Dictionary<AgentRole,ComboBox>();
        foreach(var role in Enum.GetValues<AgentRole>()){
            int y=93+(int)role*54;
            LabelAt(RoleName(role),y,16,ink,true,327);
            LabelAt(responsibilities[(int)role],y+22,13,muted,false,327);
            var box=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,FlatStyle=FlatStyle.Flat,Font=F(15),
                BackColor=soft,ForeColor=ink,AccessibleName=RoleName(role),DropDownWidth=390};
            box.SetBounds(363,y+6,305,34);
            box.Items.Add(new Option("","Автоматично"));
            foreach(var p in profiles.Where(p=>p.Text&&!p.SD).OrderBy(p=>p.Id))box.Items.Add(new Option(p.Id,p.Id));
            var selected=agentSettings.Picks.GetValueOrDefault(role,"");
            if(selected!=""&&!box.Items.Cast<Option>().Any(x=>x.Key==selected))box.Items.Add(new Option(selected,selected+" · липсва"));
            box.SelectedItem=box.Items.Cast<Option>().First(x=>x.Key==selected);
            boxes[role]=box;form.Controls.Add(box);
        }
        var parallel=new CheckBox{Checked=agentSettings.Parallel,Text="Паралелно планиране при достатъчно ресурси",ForeColor=ink};
        parallel.SetBounds(26,532,637,30);
        LabelAt("При липсващ модел или недостиг на памет AUTO избира съвместима алтернатива.",567,14,muted);
        LabelAt("Допълнителна проверка на файлове в AUTO · с потвърждение",592,14,ink,true);
        var host=new ComboBox{Font=F(14),DropDownStyle=ComboBoxStyle.DropDownList};
        host.SetBounds(26,620,318,34);host.Items.Add(new Option("","Без втори сървър"));
        foreach(var url in ServerSettings().Recent.Prepend(HomeOllama).Distinct())host.Items.Add(new Option(url,url));
        host.SelectedItem=host.Items.Cast<Option>().FirstOrDefault(o=>o.Key==agentSettings.ReviewServer)??host.Items[0];
        var remote=new TextBox{Font=F(14),Text=agentSettings.ReviewModel,PlaceholderText="Име на модел, например gemma4:12b"};
        remote.SetBounds(353,620,314,35);form.Controls.AddRange([host,remote]);
        var cancel=Btn("Отказ");cancel.DialogResult=DialogResult.Cancel;cancel.SetBounds(375,688,130,40);
        var save=Btn("Запази");save.DialogResult=DialogResult.OK;save.BackColor=blue;save.ForeColor=Color.White;save.SetBounds(516,688,151,40);
        form.Controls.AddRange([parallel,cancel,save]);form.AcceptButton=save;form.CancelButton=cancel;
        if(form.ShowDialog(this)!=DialogResult.OK)return;
        try{
            string server=((Option)host.SelectedItem!).Key;
            if(server!=""&&string.IsNullOrWhiteSpace(remote.Text))throw BadChange("Посочи името на модела за проверка.");
            SaveAgents(new(boxes.ToDictionary(x=>x.Key,x=>((Option)x.Value.SelectedItem!).Key)
                .Where(x=>x.Value!="").ToDictionary(),parallel.Checked,server,remote.Text.Trim()));
            status.Text=InAuto?"Екипът е запазен.":"Екипът е запазен. Избери AUTO за работа с различни модели.";
        }catch(Exception e){Inform(e.Message,true);}
    }
}
