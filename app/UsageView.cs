partial class Pilot {
    sealed record UsageChoice(string Key,string Name){public override string ToString()=>Name;}
    static DateTime WeekStart(DateTime d)=>d.Date.AddDays(-((int)d.DayOfWeek+6)%7);
    static Usage[] FilterUsage(Usage[] rows,DateTime from,DateTime to,string model,string project,string? chatId)=>
        rows.Where(r=>r.Day>=from.Date&&r.Day<=to.Date&&(model=="*"||r.Model==model)&&
            (project=="*"||r.Project==project)&&(chatId==null||r.Chat==chatId)).ToArray();
    void NativeUsage(){
        if(refreshStats!=null)return;
        using var form=new Form{Text="Статистика на токените",Icon=Icon,ClientSize=new Size(918,565),MinimumSize=new Size(900,510),
            BackColor=Color.White,ForeColor=ink,Font=F(14),StartPosition=FormStartPosition.CenterParent};
        Label Caption(string text,int x,int y,int width,int size=14,bool bold=false){
            var l=new Label{Text=text,Font=F(size,bold),ForeColor=bold?ink:muted,AutoEllipsis=true};
            l.SetBounds(x,y,width,size+10);form.Controls.Add(l);return l;
        }
        Caption("Използвани токени",22,15,440,23,true);
        var currentOnly=new CheckBox{Text="Само този чат",AutoSize=true,Location=new Point(747,22)};
        form.Controls.Add(currentOnly);
        ComboBox Pick(int x,int y,int width,params string[] items){
            var c=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,FlatStyle=FlatStyle.Standard};
            c.SetBounds(x,y,width,32);form.Controls.Add(c);
            if(items.Length>0){c.Items.AddRange(items);c.SelectedIndex=0;}return c;
        }
        Caption("Период",22,60,150);Caption("От",178,60,122);Caption("До",306,60,122);
        Caption("Модел",440,60,190);Caption("Проект",641,60,230);
        var period=Pick(24,83,145,"Всички периоди","Днес","Тази седмица","Този месец","Последни 7 дни","Последни 30 дни","По избор");
        DateTimePicker DateAt(int x){
            var d=new DateTimePicker{Format=DateTimePickerFormat.Custom,CustomFormat="dd.MM.yyyy",Width=119,Location=new Point(x,83)};
            form.Controls.Add(d);return d;
        }
        var start=DateAt(180);var end=DateAt(308);
        var models=Pick(442,83,191);var projects=Pick(643,83,249);
        projects.DropDownWidth=450;
        var names=Library().ToDictionary(p=>p.Id,p=>p.Title);
        string Title(string id)=>id==""?"Без проект":names.GetValueOrDefault(id,"Проект")+" · "+Clip(id,6).TrimEnd('…');
        var totals=new Label[4];
        string[] labels=["Общо токени","Входящи","Изходящи","Заявки"];
        for(int i=0;i<4;i++){
            var panel=new Panel{BackColor=i==0?Color.FromArgb(238,235,255):soft};
            panel.SetBounds(24+i*220,128,208,75);form.Controls.Add(panel);
            panel.Controls.Add(new Label{Text=labels[i],Location=new Point(12,9),AutoSize=true,ForeColor=muted});
            totals[i]=new Label{Location=new Point(10,30),Size=new Size(192,37),Font=F(23,true),ForeColor=i==0?Color.FromArgb(85,59,190):ink,AutoEllipsis=true};
            panel.Controls.Add(totals[i]);
        }
        var group=Pick(24,222,189,"По модели","По проекти","По дни","По седмици","По месеци","По заявки");
        var speed=Caption("",237,225,658);
        var grid=new ListView{View=View.Details,FullRowSelect=true,GridLines=false,HeaderStyle=ColumnHeaderStyle.Nonclickable,
            BorderStyle=BorderStyle.FixedSingle,Font=F(15),ForeColor=ink,Anchor=AnchorStyles.Left|AnchorStyles.Right|AnchorStyles.Top|AnchorStyles.Bottom};
        grid.SetBounds(24,262,868,240);
        foreach(var label in new[]{"Модел","Заявки","Вход","Изход","Общо","Токена/сек."})
            grid.Columns.Add(label,grid.Columns.Count==0?295:108,grid.Columns.Count==0?HorizontalAlignment.Left:HorizontalAlignment.Right);
        form.Controls.Add(grid);
        var info=Caption("",22,514,875);info.Height=47;info.Anchor=AnchorStyles.Left|AnchorStyles.Bottom;
        bool updating=false;
        void Fill(ComboBox picker,IEnumerable<UsageChoice> options,string all){
            var selected=(picker.SelectedItem as UsageChoice)?.Key??"*";
            picker.Items.Clear();picker.Items.Add(new UsageChoice("*",all));
            foreach(var option in options)picker.Items.Add(option);
            picker.SelectedItem=picker.Items.Cast<UsageChoice>().FirstOrDefault(c=>c.Key==selected)??picker.Items[0];
        }
        void UpdateStats(){
            if(updating||form.IsDisposed)return;
            updating=true;
            try{
                var rows=UsageRows();var today=DateTime.Today;
                if(period.SelectedIndex!=6){
                    end.Value=today;
                    start.Value=period.SelectedIndex switch{
                        1=>today,2=>WeekStart(today),3=>new DateTime(today.Year,today.Month,1),
                        4=>today.AddDays(-6),5=>today.AddDays(-29),_=>rows.Length==0?today:rows.Min(r=>r.Day)};
                }
                Fill(models,rows.Select(r=>r.Model).Distinct().Order().Select(m=>new UsageChoice(m,m)),"Всички модели");
                Fill(projects,rows.Select(r=>r.Project).Distinct().Select(id=>new UsageChoice(id,Title(id))).OrderBy(x=>x.Name),"Всички проекти");
                var data=FilterUsage(rows,start.Value,end.Value,((UsageChoice)models.SelectedItem!).Key,((UsageChoice)projects.SelectedItem!).Key,currentOnly.Checked?ChatKey:null);
                long[] numbers=[data.Sum(r=>r.Total),data.Sum(r=>r.Input),data.Sum(r=>r.Output),data.Length];
                for(int i=0;i<4;i++)totals[i].Text=numbers[i].ToString("N0");
                speed.Text=$"Задачи  {data.Select(r=>r.TaskId).Distinct().Count():N0}     ·     Средна скорост  {Rate(data)} токена/сек.";
                grid.BeginUpdate();grid.Items.Clear();
                grid.Columns[0].Text=new[]{"Модел","Проект","Ден","Седмица от","Месец","Час и модел"}[group.SelectedIndex];
                var sorted=group.SelectedIndex>=2?data.OrderByDescending(r=>r.At).ToArray():data;
                void Add(string name,IEnumerable<Usage> subset){
                    var values=subset.ToArray();
                    var item=new ListViewItem(new[]{name,values.Length.ToString("N0"),values.Sum(r=>r.Input).ToString("N0"),
                        values.Sum(r=>r.Output).ToString("N0"),values.Sum(r=>r.Total).ToString("N0"),Rate(values)});
                    if(grid.Items.Count%2==1)item.BackColor=Color.FromArgb(248,249,253);
                    grid.Items.Add(item);
                }
                if(group.SelectedIndex==5){
                    foreach(var r in sorted)Add(r.At.LocalDateTime.ToString("dd.MM.yy HH:mm:ss")+" · "+r.Model,[r]);
                }else{
                    var sets=sorted.GroupBy(r=>group.SelectedIndex switch{1=>r.Project,2=>r.Day.ToString("dd.MM.yyyy"),
                        3=>WeekStart(r.Day).ToString("dd.MM.yyyy"),4=>r.Day.ToString("MM.yyyy"),_=>r.Model});
                    foreach(var set in sets.OrderByDescending(g=>group.SelectedIndex<2?g.Sum(r=>r.Total):0))Add(group.SelectedIndex==1?Title(set.Key):set.Key,set);
                }
                info.Text=usageError!=""?usageError:start.Value.Date>end.Value.Date?"Началната дата трябва да е преди крайната.":
                    data.Length==0?"Няма отчетени заявки за избрания период и филтри.":
                    "Включени са отчетените от Ollama заявки за чат, код, планиране и тестове. Прекъснати заявки без отчет не се броят.";
            }finally{grid.EndUpdate();updating=false;}
        }
        foreach(var picker in new[]{period,models,projects,group})picker.SelectedIndexChanged+=(_,_)=>UpdateStats();
        foreach(var dt in new[]{start,end})dt.ValueChanged+=(_,_)=>{if(!updating){period.SelectedIndex=6;UpdateStats();}};
        currentOnly.CheckedChanged+=(_,_)=>UpdateStats();
        refreshStats=UpdateStats;
        try{UpdateStats();form.ShowDialog(this);}finally{refreshStats=null;}
    }
}
