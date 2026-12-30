partial class Pilot{
    Form? studioBoard;
    void OpenStudioBoard(){
        if(studioBoard is {IsDisposed:false}){studioBoard.Activate();return;}
        var pane=studioBoard=new Form{Text="LocalPilot · Екип за разработка",Icon=Icon,Font=F(15),StartPosition=FormStartPosition.CenterScreen,
            BackColor=Color.White,AutoScroll=true,ClientSize=new(948,660)};
        var summary=new Label{Text="Разработка · /exe /studio",Font=F(20,true),ForeColor=ink,Bounds=new(22,21,450,34)};
        var weekly=new CheckBox{Text="Седмичен изпит",Checked=PoolPrefs().AutoExam,Bounds=new(483,17,200,40),ForeColor=ink};
        var exam=Btn("Практически изпит");exam.SetBounds(692,16,230,40);exam.BackColor=blue;exam.ForeColor=Color.White;
        var list=new ListView{View=View.Details,FullRowSelect=true,Bounds=new(22,72,900,240),HeaderStyle=ColumnHeaderStyle.Nonclickable,BorderStyle=BorderStyle.None,ForeColor=ink};
        list.Columns.Add("Етап",150);list.Columns.Add("Модул и изпълнител",720);
        var heading=new Label{Text="Оценки по роли · успешни / общо",Bounds=new(22,320,456,34),Font=F(17,true),ForeColor=ink};
        var views=new ComboBox{Bounds=new(488,318,434,34),DropDownStyle=ComboBoxStyle.DropDownList,AccessibleName="Код по модули"};
        views.Items.Add("Оценки на моделите");views.SelectedIndex=0;
        var grades=new TextBox{ReadOnly=true,Multiline=true,Bounds=new(22,359,900,190),BackColor=soft,ForeColor=ink,BorderStyle=BorderStyle.None,ScrollBars=ScrollBars.Vertical};
        var statusLine=new Label{Bounds=new(22,565,895,90),ForeColor=muted,Text="Изпитът изпраща пет кратки задачи до включените модели в /team. Формулите се проверяват от компилатора без изпълнение. Оценките включват и реални задачи. Времето и ресурсите са за целия изпит."};
        pane.Controls.AddRange([weekly,summary,exam,list,views,heading,grades,statusLine]);
        weekly.Click+=(_,_)=>{
            try{
                Directory.CreateDirectory(root);
                LocalStore.Write(PoolFile,PoolPrefs() with{AutoExam=weekly.Checked});
                statusLine.Text=weekly.Checked?"При свободно приложение ще изпращам изпита до активните модели в /team веднъж седмично.":"Седмичният изпит е изключен.";
                nextBench=0;_=AutoBenchmark();
            }catch(Exception e){weekly.Checked=PoolPrefs().AutoExam;statusLine.Text=e.Message;}
        };
        StartUpdates();
        void StartUpdates(){
            var timer=new System.Windows.Forms.Timer{Interval=1200};
            CancellationTokenSource? probing=null;
            string prev="";
            void RefreshView(){
                var rows=live?.BoardRows()??book?.Last?.Plan?.Rows.ToArray()??[];
                var key=string.Join("\n",rows.Select(x=>x.ToString()));
                if(key!=prev){
                    prev=key;list.BeginUpdate();list.Items.Clear();
                    summary.Text="Разработка  ·  "+rows.Count(x=>x.State=="ok")+" от "+rows.Length+" готови";
                    foreach(var row in rows.OrderBy(x=>x.State switch{"active"=>0,"fail"=>1,"todo"=>2,_=>3})){
                        string state=row.State switch{"active"=>"В процес","ok"=>"Готово","fail"=>"Грешка","todo"=>"Предстои","skip"=>"Пропуснато",_=>"Непотвърдено"};
                        var item=new ListViewItem(new[]{state,row.Label}){ForeColor=row.State switch{"active"=>blue,"ok"=>Color.Teal,"fail"=>Color.Firebrick,_=>muted}};
                        list.Items.Add(item);
                    }
                    list.EndUpdate();
                }
                var scores=PoolRead<Grade>(Grades).GroupBy(x=>x.Key).Select(group=>group.Key+"   "+string.Join("    ",group.GroupBy(x=>x.Role).Select(g=>g.Key+" "+g.Count(x=>x.Success)+"/"+g.Count())));
                var text=string.Join("\r\n\r\n",scores.Concat(PoolRead<string>(Path.Combine(root,"exam-results.json")).TakeLast(8).Reverse()));
                var feeds=live?.FeedNames()??[];
                if(!feeds.SequenceEqual(views.Items.Cast<string>().Skip(1))){
                    string? selected=views.SelectedItem as string;
                    views.Items.Clear();views.Items.Add("Оценки на моделите");views.Items.AddRange(feeds);
                    views.SelectedIndex=Math.Max(0,views.Items.IndexOf(selected??""));
                }
                bool source=views.SelectedIndex>0;
                heading.Text=source?"Код на живо · "+views.SelectedItem:"Оценки по роли · успешни / общо";
                if(source)text=live!.Feed(views.SelectedItem!.ToString()!).ReplaceLineEndings("\r\n");
                if(grades.Text!=text){
                    int pos=grades.SelectionStart;
                    grades.Text=text;
                    grades.SelectionStart=source&&!grades.Focused?text.Length:Math.Min(text.Length,pos);
                    grades.ScrollToCaret();
                }
                exam.Enabled=probing!=null||active==null&&!benchRunning;
            }
            exam.Click+=async(_,_)=>{
                if(probing!=null){probing.Cancel();return;}
                if(benchRunning||active!=null)return;
                using var stop=probing=new CancellationTokenSource();
                benchRunning=true;exam.Text="Спри изпита";
                try{
                    var nodes=ReadNodes().Where(n=>n.Enabled).ToArray();
                    if(nodes.Length==0){statusLine.Text="Добави активен модел в /team.";return;}
                    statusLine.Text="Проверявам моделите · "+nodes.Length;
                    await RefreshPool(nodes,stop.Token);
                    var results=await Task.WhenAll(nodes.Select(async n=>{
                        try{await RunExam(n,stop.Token);return "";}
                        catch(Exception e){return n.Label()+" · "+TeamFailure(e);}
                    }));
                    if(!pane.IsDisposed)statusLine.Text=stop.IsCancellationRequested?"Спряно.":"Завършени изпити · "+results.Count(x=>x=="")+" от "+nodes.Length+"   "+string.Join(" ",results);
                }catch(Exception e){if(!pane.IsDisposed)statusLine.Text=e.Message;}
                finally{benchRunning=false;probing=null;if(!pane.IsDisposed){exam.Text="Практически изпит";RefreshView();}}
            };
            timer.Tick+=(_,_)=>RefreshView();
            pane.FormClosed+=(_,_)=>{timer.Dispose();probing?.Cancel();studioBoard=null;};
            pane.Show(this);RefreshView();timer.Start();
        }
    }
    sealed partial class WorkPlan{
        public PlanRow[] BoardRows()=>rows.ToArray();
    }
}
