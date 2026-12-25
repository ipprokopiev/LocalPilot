partial class Pilot {
    static string[] KnowledgeFolder(string path,CancellationToken ct,bool emptyAllowed=false){
        if(path.StartsWith(@"\\")||File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("Избери локална папка без пренасочване.");
        var opts=new EnumerationOptions{RecurseSubdirectories=true,IgnoreInaccessible=true,
            AttributesToSkip=FileAttributes.Hidden|FileAttributes.System|FileAttributes.ReparsePoint|FileAttributes.Offline};
        var paths=Directory.EnumerateFiles(path,"*",opts).Where(f=>{
            ct.ThrowIfCancellationRequested();
            return !(Path.GetFileName(f).Equals("context-options.json",StringComparison.OrdinalIgnoreCase)&&Path.GetDirectoryName(f)!.Equals(root,StringComparison.OrdinalIgnoreCase))&&!Path.GetFileName(f).StartsWith("~$")&&(IsDocument(f)||ScanImage(f));
        }).Take(501).ToArray();
        if(paths.Length>500)throw new IOException("Избери по-малка папка с до 500 документа.");
        if(!emptyAllowed&&paths.Length==0)throw new IOException("Няма поддържани документи или сканове в тази папка.");
        return paths;
    }
    void ShowKnowledge(){
        if(active!=null)return;
        watchStop?.Cancel();
        using var d=ScheduleSheet(this,"База знания",652);
        var count=ScheduleLabel(d,"",351,23,308,15,true);count.TextAlign=ContentAlignment.MiddleRight;count.ForeColor=Color.Teal;
        ScheduleLabel(d,"Текстът се пази локално. За точна фраза използвай двойни кавички.",26,58,690);
        var query=ScheduleField(d,new TextBox{PlaceholderText="Задай въпрос или потърси думи…",MaxLength=1500,Font=F(18)},27,106,409);
        var find=ScheduleField(d,Btn("Търси"),449,101,103,39);
        var ask=ScheduleField(d,Btn("Попитай AI"),562,101,155,39);
        ask.BackColor=blue;ask.ForeColor=Color.White;
        var add=ScheduleField(d,Btn("+  Файлове"),26,160,139);
        var folderButton=ScheduleField(d,Btn("+  Папка"),175,160,128);
        var refresh=ScheduleField(d,Btn("Обнови"),313,160,126);
        var remove=ScheduleField(d,Btn("Премахни"),449,160,131);
        remove.ForeColor=Color.Firebrick;
        var home=ScheduleField(d,Btn("Източници"),590,160,127);home.ForeColor=blue;
        var list=ScheduleField(d,new ListView{View=View.Details,FullRowSelect=true,HideSelection=false,BorderStyle=BorderStyle.None,
            Font=F(15),ShowItemToolTips=true,BackColor=soft,ForeColor=ink},27,218,689,d.Height-340);
        list.Columns.Add("Файл",320);list.Columns.Add("Откъси",83);list.Columns.Add("Състояние",256);
        var preview=ScheduleField(d,new RichTextBox{ReadOnly=true,DetectUrls=false,BackColor=soft,ForeColor=ink,BorderStyle=BorderStyle.None,Visible=false},27,218,689,d.Height-340);
        var detail=ScheduleLabel(d,"",26,d.Height-115,690,14);
        var message=ScheduleLabel(d,"",26,d.Height-77,560,15,true);message.Height=53;
        var stop=ScheduleField(d,Btn("Спри"),595,d.Height-68,122,40);stop.Visible=false;
        CancellationTokenSource? busy=null;
        List<KFile> files=[];
        void Selection(){
            remove.Enabled=busy==null&&list.Visible&&list.SelectedItems.Count>0;
            detail.Text=list.Visible&&list.SelectedItems.Count==1?((KFile)list.SelectedItems[0].Tag!).Path:
                list.Visible?"PDF, Word, Excel, PowerPoint, текст и сканове · до 25 MB на файл":"За връщане към списъка натисни „Източници“.";
        }
        void Sources(){
            using var store=new KnowledgeStore();
            files=store.Files();
            list.Visible=true;preview.Visible=false;
            list.BeginUpdate();
            try{
                list.Items.Clear();
                foreach(var f in files){
                    bool ok=f.Current();
                    var row=new ListViewItem(["№"+f.Id+"   "+Path.GetFileName(f.Path),f.Count.ToString(),
                        ok?(f.Note==""?"Готово":"Готово · виж бележката"):"Променен или недостъпен"]){
                        Tag=f,ToolTipText=f.Path+"\n"+f.Note,ForeColor=ok?ink:Color.Firebrick};
                    list.Items.Add(row);
                }
            }finally{list.EndUpdate();}
            count.Text=files.Count+" файла   ·   "+files.Sum(f=>f.Count)+" откъса";
            message.Text=files.Count==0?"Добави файлове или папка, за да започнеш.":"В чата използвай /kb за въпрос или /kbfind за търсене.";
            Selection();
        }
        void Preview(string text){
            list.Visible=false;preview.Text=text;preview.Visible=true;preview.SelectionStart=0;preview.ScrollToCaret();Selection();
        }
        async Task Work(Func<CancellationToken,Task> action){
            if(busy!=null)return;
            using var cts=new CancellationTokenSource();
            busy=cts;
            var controls=new Control[]{add,folderButton,refresh,home,find,ask,remove,query,list};
            foreach(var c in controls)c.Enabled=false;
            stop.Visible=true;
            try{await action(cts.Token);}
            catch(OperationCanceledException){Sources();message.Text="Спряно. Готовите файлове остават в базата.";}
            catch(Exception e){message.Text=e.Message;}
            finally{
                busy=null;stop.Visible=false;
                foreach(var c in controls)c.Enabled=true;
                Selection();
            }
        }
        async Task Import(string[] paths,CancellationToken ct,bool force=false){
            var issues=new List<string>();
            int changed=0;
            using(var store=new KnowledgeStore()){
                for(int i=0;i<paths.Length;i++){
                    ct.ThrowIfCancellationRequested();
                    string path=paths[i];
                    message.Text=$"Чета {i+1}/{paths.Length} · "+Path.GetFileName(path);
                    try{if(await Task.Run(()=>store.Index(path,ct,force),ct))changed++;}
                    catch(Exception e)when(e is not OperationCanceledException){issues.Add(path+"\n"+e.Message);}
                }
            }
            if(contextOptions.Excluded.Any(x=>paths.Contains(x,StringComparer.OrdinalIgnoreCase)))
                StoreOptions(contextOptions with{Excluded=contextOptions.Excluded.Except(paths,StringComparer.OrdinalIgnoreCase).ToArray()});
            Sources();
            message.Text=$"Обновени {changed}   ·   Без промяна {paths.Length-changed-issues.Count}   ·   Грешки {issues.Count}";
            if(issues.Count>0)Preview(string.Join("\n\n",issues));
        }
        stop.Click+=(_,_)=>busy?.Cancel();
        d.FormClosing+=(_,e)=>{if(busy!=null){e.Cancel=true;busy.Cancel();}};
        list.SelectedIndexChanged+=(_,_)=>Selection();
        home.Click+=(_,_)=>Sources();
        add.Click+=async(_,_)=>{
            using var picker=new OpenFileDialog{Multiselect=true,Filter="Документи и сканове|"+DocumentPatterns+";"+ScanPatterns};
            if(picker.ShowDialog(d)==DialogResult.OK)await Work(ct=>Import(picker.FileNames,ct));
        };
        folderButton.Click+=async(_,_)=>{
            using var picker=new FolderBrowserDialog{Description="Добави документите от папката и подпапките",UseDescriptionForTitle=true};
            if(picker.ShowDialog(d)!=DialogResult.OK)return;
            await Work(async ct=>{
                string path=picker.SelectedPath;
                var paths=await Task.Run(()=>KnowledgeFolder(path,ct),ct);
                using var confirm=DialogView(Notice.Info,"Добавяне на "+paths.Length+" файла","Ще запазя текста от папката и подпапките локално. Новите файлове се добавят при повторен избор на папката.","Добави",path);
                if(confirm.ShowDialog(d)==DialogResult.OK)await Import(paths,ct);
            });
        };
        refresh.Click+=async(_,_)=>await Work(ct=>Import(files.Select(f=>f.Path).ToArray(),ct,true));
        remove.Click+=async(_,_)=>{
            var ids=list.SelectedItems.Cast<ListViewItem>().Select(row=>((KFile)row.Tag!).Id).ToArray();
            using var confirm=DialogView(Notice.Replace,"Премахване от базата","Оригиналите и вече записаните разговори остават. Избрани файлове · "+ids.Length,"Премахни");
            if(confirm.ShowDialog(d)!=DialogResult.OK)return;
            await Work(async ct=>{
                var excluded=files.Where(f=>ids.Contains(f.Id)&&contextOptions.Folders.Any(dir=>UnderFolder(f.Path,dir))).Select(f=>f.Path);
                StoreOptions(contextOptions with{Excluded=contextOptions.Excluded.Union(excluded,StringComparer.OrdinalIgnoreCase).ToArray()});
                await Task.Run(()=>{using var store=new KnowledgeStore();store.Remove(ids);},ct);Sources();
            });
        };
        find.Click+=async(_,_)=>await Work(async ct=>{
            string text=query.Text.Trim();
            if(text==""){Sources();return;}
            message.Text="Търся в базата знания…";
            var result=await Retrieve(text,true,ct);
            Preview(result.Hits.Count==0?"Няма съвпадения.":KnowledgeText(result.Hits));
            message.Text=$"{result.Method} · Откъси {result.Hits.Count} · Пропуснати файлове {result.Stale}";
        });
        query.KeyDown+=(_,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;find.PerformClick();}};
        ask.Click+=(_,_)=>{
            if(documents.Count>0||photo!=null){message.Text="Премахни прикачените файлове от чата преди въпроса.";return;}
            if(input.TextLength!=0&&query.TextLength!=0){message.Text="В чата има чернова. Запази я или я изпрати първо.";return;}
            input.Text="/kb "+(query.TextLength==0?input.Text:query.Text.Trim());
            input.SelectionStart=input.TextLength;d.DialogResult=DialogResult.OK;
        };
        try{Sources();}catch(Exception e){Inform(e.Message,true);return;}
        d.Shown+=(_,_)=>{Selection();query.Focus();};
        if(d.ShowDialog(this)==DialogResult.OK){input.Focus();status.Text="База знания · Натисни Enter за изпращане.";}
    }
}
