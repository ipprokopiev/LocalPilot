partial class Pilot {
    Form? poolBoard;
    async Task<string> ProbeSpeed(TeamNode node,CancellationToken ct){
        try{
            try{await ValidateWorker(node,ct);}
            catch when(!ct.IsCancellationRequested){
                PushStat(SampleFile,new Sample(HostKey(node),"Тест",0,0,false,DateTimeOffset.UtcNow));
                throw;
            }
            string answer=await TeamRequest(node,"Output only the integer result, no words.","17 + 25",ct,kind:"Тест");
            return answer.Trim().TrimEnd('.')=="42"?"Точен резултат":"Неточен резултат";
        }catch(Exception e)when(!ct.IsCancellationRequested){return TeamFailure(e);}
    }
    void ShowPool(){
        if(poolBoard is {IsDisposed:false}){poolBoard.Activate();return;}
        var form=poolBoard=new Form{Text="LocalPilot · Табло на моделите",Icon=Icon,StartPosition=FormStartPosition.CenterScreen,
            BackColor=Color.White,AutoScroll=true,ClientSize=new(1020,660),Font=F(15)};
        Label LabelAt(string text,int x,int y,int w,int h=30,bool bold=false){
            var box=new Label{Text=text,UseMnemonic=false,ForeColor=bold?ink:muted,Bounds=new(x,y,w,h),Font=F(bold?19:14,bold)};
            form.Controls.Add(box);return box;
        }
        Button KeyAt(string text,int x,int y,int w){
            var b=Btn(text);b.SetBounds(x,y,w,40);form.Controls.Add(b);return b;
        }
        LabelAt("Компютри и модели",24,24,480,36,true);
        var autoTest=new CheckBox{Text="Дневен тест на активните модели",Bounds=new(412,17,350,38),Checked=PoolPrefs().AutoTest};
        form.Controls.Add(autoTest);
        var test=KeyAt("Тест на моделите",766,16,226);test.BackColor=blue;test.ForeColor=Color.White;
        var stats=LabelAt("",24,68,966,48);
        var list=new ListView{View=View.Details,FullRowSelect=true,HeaderStyle=ColumnHeaderStyle.Nonclickable,BorderStyle=BorderStyle.None,
            Bounds=new(24,118,970,236),Font=F(14),ForeColor=ink,ShowItemToolTips=true};
        foreach(var (name,width) in new[]{("Сървър и модел",242),("Дейност",145),("Ток./сек.",86),("Успех",76),("CPU",60),("RAM своб.",97),("GPU",60),("VRAM своб.",110),("Тест",84)})
            list.Columns.Add(name,width);
        form.Controls.Add(list);
        var prefs=PoolPrefs();
        var sensors=new CheckBox{Text="Чети ресурси от активните LAN адреси на TCP 11435",Checked=prefs.Sensors,Bounds=new(24,366,540,32)};
        var warm=new CheckBox{Text="Предзареждай при свободна памет",Checked=prefs.Warm,Bounds=new(580,366,420,32)};
        form.Controls.AddRange([sensors,warm]);
        LabelAt("Агент за ресурси на този компютър",24,417,850,33,true);
        LabelAt("Разреши един частен IPv4 адрес да чете само натоварването и паметта през TCP 11435 в доверена мрежа.\nСподелянето спира с изход от LocalPilot. Без агент другите модели продължават да работят.",24,452,964,55);
        LabelAt("IPv4 адрес на управляващия компютър",24,490,355,24);
        var address=new TextBox{PlaceholderText="IP на управляващия компютър",Text=meterClient,Font=F(16),Bounds=new(24,517,344,35)};
        form.Controls.Add(address);
        var toggle=KeyAt("",382,509,200);
        var studio=KeyAt("Екип и оценки",742,509,250);
        studio.Click+=(_,_)=>OpenStudioBoard();
        var note=LabelAt("",24,573,965,65);
        void MeterState(){
            toggle.Text=meterLife==null?"Включи агента":"Спри агента";address.Enabled=meterLife==null;
        }
        MeterState();
        toggle.Click+=(_,_)=>{
            try{
                if(meterLife!=null)StopMeter();else StartMeter(address.Text);
                MeterState();note.Text=meterLife==null?"Споделянето спря.":"Споделяне само към "+meterClient;
            }catch(Exception e){note.Text=e.Message;}
        };
        var lifetime=new CancellationTokenSource();
        var ct=lifetime.Token;
        var timer=new System.Windows.Forms.Timer{Interval=1500};
        var results=new Dictionary<string,string>();
        CancellationTokenSource? probing=null;
        bool updating=false;
        async Task Draw(){
            if(updating||ct.IsCancellationRequested)return;
            updating=true;
            try{
                var all=ReadNodes().Where(n=>n.Enabled).ToArray();
                var samples=PoolRead<Sample>(SampleFile);
                var recent=PoolRead<BatchStat>(BatchFile).LastOrDefault();
                stats.Text=recent==null?"Включени модели · "+all.Length+"     Успехът отчита завършени заявки. Тестът проверява отговора на 17 + 25.":
                    $"Последна група · {recent.Parts} части, {recent.Hosts} компютъра, {recent.Transfers} прехвърляния, {recent.Wall/1000d:0.0} сек. общо\nСбор от времената на успешните части · {recent.Work/1000d:0.0} сек.     Припокриване · {(double)recent.Work/Math.Max(1,recent.Wall):0.00}×";
                list.BeginUpdate();
                try{
                    list.Items.Clear();
                    foreach(var n in all){
                        var key=HostKey(n);var history=samples.Where(s=>s.Key==key).ToArray();
                        var l=PoolLoad(n);double speed=Speed(history);
                        var score=history.LastOrDefault(x=>x.Kind=="Тест");
                        var row=new ListViewItem(new[]{n.Label(),poolBusy.GetValueOrDefault(key,results.GetValueOrDefault(key,"В готовност")),
                            speed>0?speed.ToString("0.0"):"—",history.Count(s=>s.Ok)+"/"+history.Length,Percent(l?.Cpu),
                            MemoryText(l?.Total>0?l.Free:null),Percent(l?.Primary?.Busy),MemoryText(l?.Primary is {Total:>0,Used:not null} gpu?gpu.Free:null),score==null?"—":score.Ok?"✓":"×"});
                        row.ToolTipText=n.Label()+" · "+row.SubItems[1].Text;
                        if(list.Items.Count%2==0)row.BackColor=soft;
                        list.Items.Add(row);
                    }
                }finally{list.EndUpdate();}
                test.Enabled=probing!=null||all.Length>0&&active==null&&!benchRunning;
                await RefreshPool(all,ct);
            }catch(Exception e){if(!ct.IsCancellationRequested)note.Text=e.Message;}
            finally{updating=false;}
        }
        void Store(object? sender,EventArgs args){
            try{Directory.CreateDirectory(root);LocalStore.Write(PoolFile,new PoolOptions(sensors.Checked,warm.Checked,autoTest.Checked,PoolPrefs().AutoExam));}
            catch(Exception e){note.Text=e.Message;}
        }
        sensors.Click+=Store;warm.Click+=Store;
        autoTest.Click+=(_,_)=>{
            Store(null,EventArgs.Empty);
            nextBench=0;_=AutoBenchmark();
            note.Text=autoTest.Checked?"При свободно приложение ще изпращам само контролния пример 17 + 25 до активните модели веднъж дневно.":"Автоматичният тест е изключен.";
        };
        test.Click+=async(_,_)=>{
            if(probing!=null){probing.Cancel();return;}
            if(active!=null)return;
            using var stop=CancellationTokenSource.CreateLinkedTokenSource(ct);
            probing=stop;test.Text="Спри теста";
            try{
                var all=ReadNodes().Where(n=>n.Enabled).ToArray();
                note.Text="Тествам избраните модели само със задачата 17 + 25. Времето включва зареждането.";
                await Task.WhenAll(all.Select(async n=>results[HostKey(n)]=await ProbeSpeed(n,stop.Token)));
                if(!ct.IsCancellationRequested)note.Text="Тестът завърши. Успехът отчита завършените заявки. Колоната „Тест“ показва точността на контролния отговор.";
            }catch(Exception e){if(!ct.IsCancellationRequested)note.Text=stop.IsCancellationRequested?"Спряно.":e.Message;}
            finally{probing=null;if(!ct.IsCancellationRequested){test.Text="Тест на моделите";await Draw();}}
        };
        timer.Tick+=async(_,_)=>await Draw();
        form.FormClosed+=(_,_)=>{timer.Dispose();lifetime.Cancel();lifetime.Dispose();poolBoard=null;};
        form.Show(this);timer.Start();_=Draw();
    }
}
