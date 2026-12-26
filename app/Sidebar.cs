using System.Text.Json;
using System.Drawing.Drawing2D;

partial class Pilot {
    sealed class Conversation {
        public string Name{get;set;}="";
        public string? Project{get;set;}
        public bool Pinned{get;set;}
    }
    Dictionary<string,Conversation> conversations=new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> folded=new();
    readonly FlowLayoutPanel threads=new(){AutoScroll=true,WrapContents=false,FlowDirection=FlowDirection.TopDown,Margin=new(0)};
    readonly TextBox filterThreads=new(){PlaceholderText="Търси в заглавията",BorderStyle=BorderStyle.FixedSingle};
    readonly Button versionsKey=Btn("Версии и Git");
    bool navReady;
    sealed class NavItem(string caption,bool selected,bool directory,bool nested):Button{
        public bool ActionArea;
        protected override void OnPaint(PaintEventArgs e){
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            bool hover=ClientRectangle.Contains(PointToClient(MousePosition));
            g.Clear(BackColor);
            if(selected||hover){
                using var brush=new SolidBrush(selected?Color.FromArgb(222,232,255):Color.FromArgb(232,237,245));
                g.FillRoundedRectangle(brush,new Rectangle(0,0,Width-1,Height-1),new Size(15,15));
            }
            int left=directory?38:34;
            if(!directory&&!nested){
                using var glyph=new Font("Segoe MDL2 Assets",14,GraphicsUnit.Pixel);
                TextRenderer.DrawText(g,"\uE8BD",glyph,new Rectangle(9,0,23,Height),selected?blue:muted,TextFormatFlags.VerticalCenter);
            }
            if(directory){
                using var pen=new Pen(Color.FromArgb(80,85,96),1.35f){LineJoin=LineJoin.Round};
                g.DrawLines(pen,new Point[]{new(11,25),new(10,13),new(16,13),new(18,15),new(26,15),new(26,18)});
                g.DrawPolygon(pen,new Point[]{new(11,25),new(13,18),new(28,18),new(26,25)});
            }
            TextRenderer.DrawText(g,caption,Font,new Rectangle(left,0,Width-left-32,Height),selected?Color.FromArgb(26,67,153):ink,
                TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix);
            if(directory||hover)TextRenderer.DrawText(g,directory?"＋":"•••",Font,new Rectangle(Width-33,0,32,Height),muted,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
            else if(selected)g.FillEllipse(Brushes.DodgerBlue,Width-23,Height/2-4,9,9);
            if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(g,ClientRectangle);
        }
        protected override void OnMouseDown(MouseEventArgs e){ActionArea=e.X>Width-34;base.OnMouseDown(e);}
        protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);Invalidate();}
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);Invalidate();}
        protected override void Dispose(bool disposing){
            if(disposing)ContextMenuStrip?.Dispose();base.Dispose(disposing);
        }
    }
    void SideLayout(){
        strip.SuspendLayout();strip.Width=288;strip.Padding=new(12,9,10,6);
        strip.BackColor=canvas;strip.AutoScroll=false;
        var identity=new QuietPanel{Size=new Size(264,48),Margin=new Padding(0,0,0,7)};
        identity.Paint+=(_,e)=>{
            Emblem(e.Graphics,24,24,16);
            using var name=F(21,true);
            TextRenderer.DrawText(e.Graphics,"LocalPilot",name,new Rectangle(47,0,148,48),ink,TextFormatFlags.VerticalCenter);
        };
        var actions=Btn("•••");actions.SetBounds(217,4,43,39);actions.BackColor=Color.White;actions.AccessibleName="Още действия";
        identity.Controls.Add(actions);strip.Controls.Add(identity);
        var popup=new ContextMenuStrip{Font=F(15),ShowImageMargin=false};
        actions.Disposed+=(_,_)=>popup.Dispose();
        popup.Items.Add("Инструменти     Ctrl+K",null,(_,_)=>CommandPalette());
        foreach(var title in new[]{"Избери проект","Създай .exe","Редактирай проект","Тествай проект","Браузър","История","Копирай отговора","Запази кода","Редактирай въпроса","Експорт"}){
            popup.Items.Add(title,null,(_,_)=>InvokeAction(title));
        }
        popup.Items.Add(new ToolStripSeparator());
        popup.Items.Add(AutonomyMenu());
        popup.Items.Add("Canvas     Ctrl+Shift+E",null,(_,_)=>OpenCanvas());
        popup.Items.Add(WritingMenu());
        popup.Items.Add(SearchMenu());
        popup.Items.Add("Диагностика и логове…     F12",null,(_,_)=>ShowReport());
        popup.Items.Add("Библиотека     Ctrl+Shift+L",null,(_,_)=>ShowShelf());
        popup.Items.Add("Демонстрации…",null,async(_,_)=>await ShowDemos());
        popup.Items.Add("Разпределена работа…",null,(_,_)=>ShowNodes(this));
        popup.Items.Add("Екип от AI агенти…",null,(_,_)=>ShowAgents());
        popup.Items.Add("Публикувай проект в GitHub…",null,(_,_)=>{
            if(active!=null||publishing){Inform("Изчакай текущата задача да приключи.");return;}
            if(input.TextLength!=0||photo!=null){Inform("Запази черновата си, след което напиши /publish ИмеНаПроект.");return;}
            input.Text="/publish MyProject";input.Focus();input.Select(9,9);
            status.Text="Избери име за ново частно хранилище. Ще прегледаш файловете преди качване.";
        });
        popup.Items.Add("Памет за поправки…",null,(_,_)=>ShowLearning());
        popup.Items.Add(updateButton);
        popup.Items.Add(autoUpdates);
        actions.Click+=(_,_)=>popup.Show(actions,0,actions.Height);
        tips.SetToolTip(actions,"Избери проект, програмиране, браузър, настройки и експорт");
        void Pair(Button first,Button second,int width){
            var row=new Panel{Size=new Size(264,40),Margin=new Padding(0,0,0,3)};
            first.SetBounds(0,0,width,38);second.SetBounds(width+5,0,259-width,38);
            row.Controls.AddRange([first,second]);strip.Controls.Add(row);
        }
        reset.Width=264;reset.Margin=new(0,0,0,7);strip.Controls.Add(reset);
        tips.SetToolTip(reset,"Нов чат · Ctrl+N");
        libraryKey.Text="Проекти";versionsKey.Text="Версии";
        tips.SetToolTip(versionsKey,"Версии и Git");
        versionsKey.BackColor=libraryKey.BackColor=Color.White;
        libraryKey.Font=versionsKey.Font=F(14,true);versionsKey.ForeColor=blue;
        Pair(libraryKey,versionsKey,137);
        versionsKey.Click+=(_,_)=>InvokeAction("Версии и Git");
        resumeKey.Width=264;resumeKey.Margin=new(0,1,0,3);strip.Controls.Add(resumeKey);
        filterThreads.Width=214;filterThreads.Margin=new(0);filterThreads.Font=F(14);filterThreads.BorderStyle=BorderStyle.None;filterThreads.Location=new(32,8);
        var searchField=new Surface{Tint=Color.White};searchField.Size=new Size(260,34);searchField.Margin=new Padding(2,5,0,4);searchField.BackColor=canvas;
        searchField.Paint+=(_,e)=>{e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;using var pen=new Pen(muted,1.4f);
            e.Graphics.DrawEllipse(pen,10,9,11,11);e.Graphics.DrawLine(pen,19,19,24,24);};
        searchField.Controls.Add(filterThreads);
        filterThreads.TextChanged+=(_,_)=>RefreshThreads();strip.Controls.Add(searchField);
        threads.Width=264;threads.BackColor=strip.BackColor;strip.Controls.Add(threads);
        var desktopKey=Btn("Windows и приложения");desktopKey.Width=260;desktopKey.Margin=new(2,2,0,2);desktopKey.BackColor=Color.FromArgb(235,231,255);desktopKey.ForeColor=Color.FromArgb(76,51,170);
        desktopKey.Click+=async(_,_)=>{
            if(active!=null)return;
            if(input.TextLength==0&&documents.Count==0&&photo==null){input.Text="/pc";await Run();return;}
            if(!DesktopRequest(input.Text))input.Text="/pc "+input.Text;
            input.Focus();input.SelectionStart=input.TextLength;
            status.Text="Например /pc натисни бутона Добави • Enter за избор на прозорец";
        };
        tips.SetToolTip(desktopKey,"/pc • управление на приложения, прозорци и прехвърляне на текст. Ctrl + Alt + F8 спира задачата.");
        var knowledgeKey=Btn("База знания");knowledgeKey.ForeColor=Color.Teal;knowledgeKey.BackColor=Color.FromArgb(224,246,242);
        knowledgeKey.Click+=(_,_)=>InvokeAction("База знания");
        tips.SetToolTip(knowledgeKey,"Локални файлове · /kb за въпрос и /kbfind за търсене");
        strip.Controls.Add(desktopKey);
        knowledgeKey.Width=260;knowledgeKey.Height=38;knowledgeKey.Margin=new(2,2,0,2);strip.Controls.Add(knowledgeKey);
        settingsKey.Width=260;settingsKey.Height=38;settingsKey.Margin=new(2,2,0,2);
        settingsKey.BackColor=Color.FromArgb(229,240,255);
        tips.SetToolTip(settingsKey,"Настройки • инсталиране на модели, задачи и търсачка");
        var scheduleKey=Btn("График");scheduleKey.Click+=(_,_)=>InvokeAction("График");
        scheduleKey.BackColor=Color.White;Pair(settingsKey,scheduleKey,141);
        foreach(var box in new[]{save,agent}){box.Font=F(14);box.Margin=new(7,4,0,3);strip.Controls.Add(box);}
        void ResizeList(){threads.Height=Math.Max(100,strip.ClientSize.Height-410-(resumeKey.Visible?44:0));}
        strip.Resize+=(_,_)=>ResizeList();resumeKey.VisibleChanged+=(_,_)=>ResizeList();
        ResizeList();strip.ResumeLayout();
    }
    static string ChatTitle(List<Turn> turns)=>Clip((turns.FirstOrDefault(x=>x.role=="user")?.content??"Разговор").ReplaceLineEndings(" ").Trim(),120);
    void InitThreads(){
        var meta=Path.Combine(library,"chats.index");
        if(File.Exists(meta))try{conversations=JsonSerializer.Deserialize<Dictionary<string,Conversation>>(File.ReadAllText(meta))??new();}catch(JsonException){}
        var groups=Library();
        foreach(var path in Directory.GetFiles(archive,"*.json")){
            var file=Path.GetFileName(path);
            if(conversations.ContainsKey(file)||Linked(path))continue;
            try{
                var turns=ReadChat(path);
                if(turns?.Count>0)conversations[file]=new(){Name=ChatTitle(turns),Project=groups.FirstOrDefault(b=>b.Chat==file)?.Id};
            }catch(Exception e)when(e is JsonException or IOException or InvalidDataException or UnauthorizedAccessException){}
        }
        navReady=true;RefreshThreads();
        save.CheckedChanged+=(_,_)=>Remember();
        if(book is {Generated:true} project&&PilotProject(project.Folder)&&!File.Exists(Path.Combine(Vault(project),"HEAD"))){
            try{SnapshotCode(project,"Начална версия");}catch(Exception e){Say("LocalPilot","Няма първа версия • "+e.Message);}
        }
    }
    void SaveThreads(){
        Atomic("chats.index",JsonSerializer.Serialize(conversations));RefreshThreads();
    }
    void RememberThread(){
        if(current==null)return;
        string file=Path.GetFileName(current);
        if(!conversations.TryGetValue(file,out var item))conversations[file]=item=new(){Name=ChatTitle(history)};
        item.Project=book?.Id;
        if(book!=null)folded.Remove(book.Id);
        SaveThreads();
    }
    void SwitchThread(string file){
        if(active!=null||Path.GetFileName(file)!=file)return;
        var path=Path.Combine(archive,file);
        try{
            if(!File.Exists(path)||Linked(path))throw new IOException("Липсва локалният чат.");
            var turns=ReadChat(path);
            Detach();current=path;history=turns;foreach(var t in history)Replay(t);
            if(conversations.TryGetValue(file,out var info)&&Library().Find(p=>p.Id==info.Project) is {} selected){
                selected.Chat=file;
                if(save.Checked)OpenBook(selected);
                else{book=selected;dir=book.Generated?DefaultFolder:book.Folder;projectChosen=!book.Generated;if(book.Generated&&PilotProject(book.Folder))BindApp(book.Folder,book.Goal);SaveBook(true);}
            }else RestoreBuild();
            Remember();RefreshThreads();
        }catch(Exception e){Inform(e.Message,true);}
    }
    void NewProjectThread(ProjectLog b){
        Detach();b.Chat=null;OpenBook(b);RefreshThreads();input.Focus();
    }
    void RefreshThreads(){
        if(!navReady||IsDisposed)return;
        DrawUsage();
        var old=-threads.AutoScrollPosition.Y;
        threads.SuspendLayout();
        try{
            foreach(var c in threads.Controls.Cast<Control>().ToArray())c.Dispose();
            string query=filterThreads.Text.Trim();
            var groups=Library();
            var chats=conversations.Where(c=>c.Value!=null&&c.Value.Name!=null&&Path.GetFileName(c.Key)==c.Key&&File.Exists(Path.Combine(archive,c.Key)))
                .OrderByDescending(c=>File.GetLastWriteTimeUtc(Path.Combine(archive,c.Key))).ToList();
            bool Matches(string s)=>s.Contains(query,StringComparison.OrdinalIgnoreCase);
            void Title(string text)=>threads.Controls.Add(new Label{Text=text,Margin=new(9,12,0,2),Size=new Size(222,25),ForeColor=Color.FromArgb(109,115,126),Font=F(14,true)});
            NavItem Item(string title,bool selected,bool directory=false,bool nested=false){
                var item=new NavItem(title,selected,directory,nested){Size=new Size(242,37),Text=title,AccessibleName=title,Margin=new(0,1,0,1),Font=F(15),BackColor=strip.BackColor,Cursor=Cursors.Hand};
                tips.SetToolTip(item,title);threads.Controls.Add(item);return item;
            }
            void Chat(string file,Conversation data,bool nested=false){
                var row=Item(data.Name,Path.GetFileName(current)==file,false,nested);
                var menu=row.ContextMenuStrip=new ContextMenuStrip{ShowImageMargin=false,Font=F(15)};
                menu.Items.Add(data.Pinned?"Откачи":"Закачи най-горе",null,(_,_)=>{data.Pinned=!data.Pinned;BeginInvoke(SaveThreads);});
                menu.Items.Add("Преименувай",null,(_,_)=>{
                    string name=Microsoft.VisualBasic.Interaction.InputBox("Име на разговора","Преименувай",data.Name).Trim();
                    if(name!=""){data.Name=Clip(name,120);BeginInvoke(SaveThreads);}
                });
                row.Click+=(_,_)=>{if(row.ActionArea)menu.Show(row,row.Width-35,row.Height);else SwitchThread(file);};
            }
            var pinned=chats.Where(c=>c.Value.Pinned&&Matches(c.Value.Name)).ToList();
            if(pinned.Count>0){Title("Закачени");foreach(var x in pinned)Chat(x.Key,x.Value);}
            if(groups.Count>0)Title("Проекти");
            foreach(var b in groups){
                var children=chats.Where(c=>c.Value.Project==b.Id&&!c.Value.Pinned&&(Matches(b.Title)||Matches(c.Value.Name))).ToList();
                if(!Matches(b.Title)&&children.Count==0)continue;
                var row=Item(b.Title,book?.Id==b.Id&&current==null,true);
                tips.SetToolTip(row,b.Title+" • ＋ за нов чат в проекта");
                row.Click+=(_,_)=>{
                    if(row.ActionArea){NewProjectThread(b);return;}
                    if(children.Count==0){Detach();OpenBook(b);}
                    else if(!folded.Add(b.Id))folded.Remove(b.Id);
                    RefreshThreads();
                };
                if(query!=""||!folded.Contains(b.Id))foreach(var x in children)Chat(x.Key,x.Value,true);
                if(!chats.Any(c=>c.Value.Project==b.Id)&&b.Events.Count>0){
                    var summary=Item("Дневник на проекта",false,false,true);
                    tips.SetToolTip(summary,"Задачи и резултати от паметта на проекта");
                    summary.Click+=(_,_)=>{
                        Detach();OpenBook(b);
                        if(book?.Id==b.Id){input.Text="/status";ShowRecap();}
                    };
                }
            }
            Title("Разговори");
            foreach(var c in chats.Where(c=>!c.Value.Pinned&&groups.All(b=>b.Id!=c.Value.Project)&&Matches(c.Value.Name)))Chat(c.Key,c.Value);
            if(chats.Count==0)threads.Controls.Add(new Label{Text="Тук ще се показват запазените чатове.",Margin=new(9,4,0,0),Size=new Size(218,50),ForeColor=muted,Font=F(14)});
        }finally{threads.ResumeLayout(true);threads.AutoScrollPosition=new Point(0,old);}
    }
}

