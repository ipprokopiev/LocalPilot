using System.Text;
partial class Pilot {
    static string Compare(ProjectLog b,RevisionInfo first,RevisionInfo last){
        var repo=Vault(b);
        return Git(repo,repo,"diff","--no-ext-diff","--no-textconv","--stat","--patch",first.Hash,last.Hash,"--");
    }
    static string GitOverview(string dir){
        var top=Git(dir,null,"rev-parse","--show-toplevel").Trim();
        if(!Path.GetFullPath(top).Equals(Path.GetFullPath(dir),StringComparison.OrdinalIgnoreCase))
            throw new IOException("Избери корена на Git проекта • "+top);
        string log;
        try{log=Git(dir,null,"log","-20","--oneline","--decorate");}catch(IOException){log="Няма достъпна история.";}
        return "Git • "+dir+"\n\n"+Git(dir,null,"status","--short","--branch")+"\n"+log+
            "\n\nПодготвени промени\n"+Git(dir,null,"diff","--cached","--no-ext-diff","--no-textconv")+
            "\nРаботна папка\n"+Git(dir,null,"diff","--no-ext-diff","--no-textconv");
    }
    void ShowVersions(){
        if(active!=null)return;
        if(book==null||book.Folder==""){Inform("Отвори проект от „Моите проекти“ или избери папка.");return;}
        var b=book;
        using var form=new Form{Text="Версии и Git",Icon=Icon,ClientSize=new Size(966,655),MinimumSize=new Size(930,560),BackColor=Color.White,Font=F(15),StartPosition=FormStartPosition.CenterParent};
        var headline=new Label{Text="Версии   /   "+b.Title,Font=F(21,true),ForeColor=ink,AutoEllipsis=true};
        headline.SetBounds(23,18,900,32);
        var hint=new Label{Text="Избери две версии за сравнение. Възстановява се версията вдясно.",ForeColor=muted,AutoEllipsis=true};
        hint.SetBounds(24,56,900,28);
        ComboBox PickAt(int x){
            var pick=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,DropDownWidth=680,IntegralHeight=false,DropDownHeight=340};
            pick.SetBounds(x,90,405,36);return pick;
        }
        var a=PickAt(24);var z=PickAt(485);
        var arrow=new Label{Text="→",Location=new Point(443,88),Font=F(20),Size=new Size(40,34)};
        var view=new RichTextBox{ReadOnly=true,DetectUrls=false,WordWrap=false,BorderStyle=BorderStyle.None,Font=new Font("Consolas",10.5f),BackColor=Color.FromArgb(245,247,251),ForeColor=ink,Anchor=AnchorStyles.Top|AnchorStyles.Bottom|AnchorStyles.Left|AnchorStyles.Right};
        view.SetBounds(24,136,918,432);
        var saveVersion=Btn("Запази версия");var restore=Btn("Върни избраната");var git=Btn("Git · статус");var compare=Btn("Сравни");var commit=Btn("Git · commit");
        restore.ForeColor=Color.White;restore.BackColor=blue;
        Button[] buttons=[saveVersion,git,commit,compare,restore];
        for(int i=0;i<buttons.Length;i++){var bt=buttons[i];bt.SetBounds(24+i*178,590,168,42);bt.Anchor=AnchorStyles.Left|AnchorStyles.Bottom;form.Controls.Add(bt);}
        form.Controls.AddRange([headline,hint,a,z,arrow,view]);
        bool busy=false;
        form.FormClosing+=(_,e)=>e.Cancel=busy;
        async Task RunUi(Func<Task> work){
            if(busy)return;
            busy=true;foreach(Control c in buttons.Cast<Control>().Append(a).Append(z))c.Enabled=false;
            try{await work();}catch(Exception e){view.Text=e.Message;}
            finally{busy=false;foreach(Control c in buttons.Cast<Control>().Append(a).Append(z))c.Enabled=true;}
        }
        void Render(string text){
            text=Clip(text.ReplaceLineEndings("\n"),180000);
            view.Text=text.Length==0?"Няма промени в кода.":text;
            int pos=0;
            foreach(var l in text.Split('\n').Take(2000)){
                if(l.StartsWith('+')||l.StartsWith('-')||l.StartsWith("@@")){
                    view.Select(pos,l.Length);view.SelectionColor=l.StartsWith('+')?Color.DarkGreen:l.StartsWith('-')?Color.Firebrick:blue;
                }
                pos+=l.Length+1;
            }
            view.Select(0,0);view.ScrollToCaret();
        }
        async Task Diff(){
            if(a.SelectedItem is RevisionInfo from&&z.SelectedItem is RevisionInfo to){
                hint.Text="Сравнение от "+from.Hash[..7]+" към "+to.Hash[..7]+"   ·   зелено за добавени редове, червено за премахнати";
                Render(await Task.Run(()=>Compare(b,from,to)));
            }
        }
        async Task Populate(){
            var list=await Task.Run(()=>Versions(b));a.Items.Clear();z.Items.Clear();
            if(list.Count==0){view.Text="Няма версии. Натисни „Запази версия“ за първия запис на поддържаните изходни файлове.";return;}
            a.Items.AddRange(list.ToArray());z.Items.AddRange(list.ToArray());
            a.SelectedIndex=Math.Min(1,list.Count-1);z.SelectedIndex=0;
            if(list.Count==1)view.Text="Запазена е една версия. При следващата промяна ще можеш да сравниш кода.";else await Diff();
        }
        form.Shown+=async(_,_)=>await RunUi(async()=>{
            if(b.Generated&&PilotProject(b.Folder)&&!File.Exists(Path.Combine(Vault(b),"HEAD")))
                await Task.Run(()=>SnapshotCode(b,"Начална версия"));
            await Populate();
        });
        compare.Click+=async(_,_)=>await RunUi(Diff);
        a.SelectedIndexChanged+=async(_,_)=>await RunUi(Diff);
        z.SelectedIndexChanged+=async(_,_)=>await RunUi(Diff);
        saveVersion.Click+=async(_,_)=>await RunUi(async()=>{
            await Task.Run(()=>SnapshotCode(b,"Ръчна версия",force:true));await Populate();
        });
        git.Click+=async(_,_)=>await RunUi(async()=>{
            hint.Text="Git на работната папка   ·   локалните версии на LocalPilot са в отделно хранилище";
            try{Render(await Task.Run(()=>GitOverview(b.Folder)));}
            catch(IOException e){view.Text=e.Message+"\n\nХранилище с версиите на LocalPilot\n"+Vault(b);}
        });
        commit.Click+=async(_,_)=>await RunUi(async()=>{
            var status=await Task.Run(()=>GitOverview(b.Folder));Render(status);
            string staged=Git(b.Folder,null,"diff","--cached","--name-status");
            string tree=Git(b.Folder,null,"write-tree");
            if(staged==""){view.Text="Няма подготвени промени в Git.\n\n"+view.Text;return;}
            using var dialog=new Form{Text="Локален Git commit",ClientSize=new Size(620,380),StartPosition=FormStartPosition.CenterParent,Font=F(15),BackColor=Color.White};
            var files=new RichTextBox{Text=staged,ReadOnly=true,DetectUrls=false};files.SetBounds(20,18,580,215);
            var input=new TextBox{PlaceholderText="Съобщение за commit"};input.SetBounds(20,254,580,36);
            var ok=Btn("Създай commit");ok.SetBounds(410,309,190,43);ok.DialogResult=DialogResult.OK;
            dialog.Controls.AddRange([files,input,ok]);
            if(dialog.ShowDialog(form)!=DialogResult.OK||input.Text.Trim()=="")return;
            if(Git(b.Folder,null,"write-tree")!=tree)throw new IOException("Подготвените промени са различни. Прегледай ги отново.");
            var message=input.Text.Trim();
            Render(await Task.Run(()=>Git(b.Folder,null,"commit","-m",message)));
        });
        restore.Click+=async(_,_)=>await RunUi(async()=>{
            if(z.SelectedItem is not RevisionInfo target)return;
            if(b.Last?.Pending==true)throw new IOException("Първо приключи или отмени прекъснатата задача.");
            var before=await Task.Run(()=>Sources(b));var after=await Task.Run(()=>Extract(b,target));
            var diff=Delta(before,after);
            if(diff.Length==0){view.Text="Текущият код вече съвпада с тази версия.";return;}
            var files=string.Join("\n",diff.Select(k=>(!after.ContainsKey(k)?"Преместване в резервна папка":!before.ContainsKey(k)?"Възстановяване":"Замяна")+" · "+k));
            if(!AskUser(Notice.Replace,"Връщане към "+target.Hash[..7]+"?",b.Generated?"Ще запазя текущия код и ще отворя отделна папка.":"Ще запазя текущата версия и ще променя показаните файлове. Останалите файлове се запазват.","Възстанови",target.Label,files))return;
            await Task.Run(()=>RestoreFiles(b,target,before,after));
            if(b.Generated)BindApp(b.Folder,b.Goal);
            string result="Възстановен код от "+target.Hash[..7]+" • "+b.Folder+"\n"+files+
                (b.Generated&&!File.Exists(Path.Combine(b.Folder,"MyApp.exe"))?"\nИзползвай /test за нова компилация.":"");
            b.Events.Add(new MemoryItem{Task="Връщане към "+target.Hash[..7],Outcome=result,Version=b.Folder,Pending=false});
            b.Files=after.Keys.ToList();SaveBook(true);Say("LocalPilot",result);history.Add(new("user","Възстанови версия "+target.Hash[..7]));history.Add(new("assistant",result));Persist();
            await Task.Run(()=>SnapshotCode(b,"Възстановена "+target.Hash[..7],after,true));await Populate();
        });
        form.ShowDialog(this);
        
    }
}
