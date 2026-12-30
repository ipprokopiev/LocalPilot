partial class Pilot {
    Action<bool> SetupLibrary(Sheet d,Panel host,ToolTip tips,Dictionary<Job,string> draft,Action redraw,Action serverChanged,Action<int> showCount){
        var field=new Surface{Tint=soft};field.SetBounds(0,0,550,42);
        var query=new TextBox{BorderStyle=BorderStyle.None,Font=F(16),BackColor=soft,ForeColor=ink,MaxLength=150};
        query.SetBounds(43,10,493,26);field.Controls.Add(query);
        query.AccessibleName="Търсене на модели";
        field.Paint+=(_,e)=>{
            e.Graphics.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var pen=new Pen(muted,1.6f);
            e.Graphics.DrawEllipse(pen,15,12,13,13);e.Graphics.DrawLine(pen,26,23,32,29);
        };
        field.Click+=(_,_)=>query.Focus();
        var add=Btn("Инсталирай");add.SetBounds(559,0,169,42);add.BackColor=blue;add.ForeColor=Color.White;
        var list=new Panel{AutoScroll=true};list.SetBounds(0,54,738,host.Height-115);
        var note=new Label{Font=F(14),ForeColor=muted,AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft,UseMnemonic=false};
        note.SetBounds(0,host.Height-56,724,36);
        var meter=new ProgressBar{Visible=false,MarqueeAnimationSpeed=32};meter.SetBounds(1,host.Height-14,592,7);
        var stop=Btn("Спри");stop.SetBounds(612,host.Height-49,114,40);stop.Visible=false;stop.ForeColor=Color.Firebrick;
        host.Controls.AddRange([field,add,list,note,meter,stop]);
        bool browse=false;
        int sourceFilter=0;
        var sources=new[]{Btn("Всички"),Btn("Локални"),Btn("LAN")};
        for(int i=0;i<sources.Length;i++){
            var button=sources[i];
            button.SetBounds(i*125,51,118,32);button.Font=F(14,true);

            host.Controls.Add(button);
        }
        var activeLabel=new Label{AutoEllipsis=true,TextAlign=ContentAlignment.MiddleRight,Font=F(13),ForeColor=muted};
        activeLabel.SetBounds(379,51,345,32);host.Controls.Add(activeLabel);
        InventorySource[] peers=[];
        CancellationTokenSource? loading=null;
        Uri? loadedFor=null;
        async Task LoadPeers(){
            var current=api.BaseAddress!;
            var pending=new CancellationTokenSource();
            loading?.Cancel();loading=pending;
            if(loadedFor!=current)peers=[];
            loadedFor=current;
            try{
                var policy=Access();
                var targets=InventoryPeers(current,ServerSettings(),policy).ToArray();
                if(targets.Length>0)activeLabel.Text="Проверявам моделите…";
                var result=await Task.WhenAll(targets.Select(s=>ReadInventory(s,policy,pending.Token)));
                if(pending.IsCancellationRequested||d.IsDisposed||current!=api.BaseAddress)return;
                peers=result;
            }catch(Exception e){
                if(!pending.IsCancellationRequested&&!d.IsDisposed){peers=[];StatusLine(e.Message,true);}
            }finally{
                if(loading==pending){
                    loading=null;
                    if(!d.IsDisposed&&!pending.IsCancellationRequested&&current==api.BaseAddress)DrawList();
                }
                pending.Dispose();
            }
        }
        CancellationTokenSource? operation=null;
        void StatusLine(string text,bool error=false){
            note.Text=text;note.ForeColor=error?Color.Firebrick:muted;tips.SetToolTip(note,text);
        }
        foreach(var (button,index) in sources.Select((b,i)=>(b,i)))
            button.Click+=(_,_)=>{sourceFilter=index;DrawList();};
        stop.Click+=(_,_)=>{stop.Enabled=false;operation?.Cancel();};
        d.FormClosing+=(_,e)=>{
            if(operation!=null&&e.CloseReason==CloseReason.UserClosing){
                e.Cancel=true;d.DialogResult=DialogResult.None;
                StatusLine("Изчакай операцията да приключи или натисни „Спри“.");
            }
        };
        d.FormClosed+=(_,_)=>{loading?.Cancel();operation?.Cancel();};
        async Task Manage(string id,bool remove){
            if(operation!=null)return;
            if(scanning){StatusLine("Изчакай проверката на моделите.");return;}
            if(OnLan&&!remove){
                using var confirm=DialogView(Notice.Info,"Да изтегля ли модела на LAN сървъра?",
                    "Операцията използва диска и връзката на "+api.BaseAddress!.Authority+".","Изтегли",id);
                if(confirm.ShowDialog(d)!=DialogResult.OK)return;
            }
            if(remove){
                var roles=string.Join(", ",assignments.Where(x=>x.Value==id).Select(x=>TitleOf(x.Key)));
                using var confirm=DialogView(Notice.Replace,"Да премахна ли модела?",
                    "Ще го изтрия от "+api.BaseAddress+" за всички приложения. Ако е избран за чата, ще включа AUTO."+
                    (roles==""?"":" Ще върна автоматичния избор за "+roles+"."),"Премахни",id);
                if(confirm.ShowDialog(d)!=DialogResult.OK)return;
            }
            using var cancel=new CancellationTokenSource();
            operation=cancel;
            var locked=d.Controls.OfType<Button>().Where(b=>b.Enabled).ToArray();
            foreach(var button in locked)button.Enabled=false;
            query.Enabled=add.Enabled=list.Enabled=false;
            note.Width=596;meter.Style=ProgressBarStyle.Marquee;meter.Visible=true;
            stop.Enabled=stop.Visible=!remove;
            StatusLine((remove?"Премахвам ":"Свързвам се с Ollama · ")+id);
            try{
                await TransferModel(id,remove,(text,percent)=>{
                    if(d.IsDisposed)return;
                    StatusLine(id+"  ·  "+text);
                    meter.Style=percent<0?ProgressBarStyle.Marquee:ProgressBarStyle.Continuous;
                    if(percent>=0)meter.Value=percent;
                },cancel.Token);
                if(d.IsDisposed)return;
                stop.Enabled=false;
                StatusLine("Проверявам списъка в Ollama…");
                if(remove){
                    if(model.SelectedItem as string==id){model.SelectedItem=AutoId;preferred=AutoId;}
                    if(lastManual==id)lastManual="";
                    foreach(var role in draft.Where(kv=>kv.Value==id).Select(kv=>kv.Key).ToList())draft[role]="auto";
                    if(assignments.ContainsValue(id))
                        SaveRoles(assignments.ToDictionary(k=>k.Key,k=>k.Value==id?"auto":k.Value),sdEnabled);
                    Remember();
                }
                await RefreshProfiles(false,true);
                if(d.IsDisposed)return;
                if(profiles.Any(p=>p.Id.Equals(id,StringComparison.OrdinalIgnoreCase))==remove)
                    throw new IOException("Ollama не потвърди промяната в списъка с локални модели. Натисни „Обнови“.");
                redraw();
                StatusLine(remove?"Премахнат модел · "+id:"Готово · "+id+" е наличен в „Инсталирани“.");
            }catch(OperationCanceledException){
                if(!d.IsDisposed)StatusLine(cancel.IsCancellationRequested?"Спряно. За нов опит натисни бутона за инсталиране или обновяване.":"Ollama не отговори навреме. Опитай пак.",true);
            }catch(Exception e){
                if(!d.IsDisposed)StatusLine(e is HttpRequestException?"Няма връзка с "+api.BaseAddress+". Провери „Сървър“.":e.Message,true);
            }finally{
                operation=null;
                if(!d.IsDisposed){
                    foreach(var button in locked)button.Enabled=true;
                    query.Enabled=list.Enabled=true;note.Width=724;meter.Visible=stop.Visible=false;
                    DrawList();
                }
            }
        }
        void PickModel(string id){
            if(!model.Items.Contains(id))return;
            model.SelectedItem=id;lastManual=id;Remember();
            redraw();StatusLine("Избран за чата · "+id+"  ·  За автоматичен избор върни AUTO над чата.");
        }
        async Task Connect(Uri target,string? id){
            if(operation!=null||scanning){StatusLine("Изчакай текущата проверка.");return;}
            var destination=target.IsLoopback?"този компютър":target.Authority;
            using var confirm=DialogView(Notice.Info,"Да сменя ли сървъра за чата?",
                "Следващите заявки ще отиват към "+destination+". Незапазените настройки по задачи ще се изчистят.",
                id==null?"Свържи":"Избери",id??target.Authority);
            if(confirm.ShowDialog(d)!=DialogResult.OK)return;
            using var cancel=new CancellationTokenSource();
            operation=cancel;
            var buttons=d.Controls.OfType<Button>().Where(b=>b.Enabled).ToArray();
            foreach(var button in buttons)button.Enabled=false;
            list.Enabled=false;
            StatusLine("Свързвам се с "+destination+"…");
            try{
                await ProbeServer(target,cancel.Token);
                if(d.IsDisposed)return;
                await ActivateServer(target,ServerSettings().Recent);
                if(d.IsDisposed)return;
                serverChanged();
                if(id!=null&&model.Items.Contains(id))PickModel(id);
                else StatusLine(id==null?"Активен сървър · "+destination:"Моделът вече не е наличен. Натисни „Обнови“. ",id!=null);
            }catch(Exception e){
                if(!d.IsDisposed)StatusLine(e is HttpRequestException or OperationCanceledException?"Няма връзка с "+destination:e.Message,true);
            }finally{
                operation=null;
                if(!d.IsDisposed){
                    foreach(var b in buttons)b.Enabled=true;
                    list.Enabled=true;DrawList();
                }
            }
        }
        void DrawList(){
            var filter=query.Text.Trim();
            var current=api.BaseAddress!;
            var entries=profiles.Select(p=>(Address:p.SD?new Uri(HomeOllama):current,Model:p))
                .Concat(peers.Where(s=>s.Address!=current).SelectMany(s=>s.Models.Select(p=>(Address:s.Address,Model:p)))).ToArray();
            int local=entries.Count(x=>x.Address.IsLoopback);
            showCount(entries.Length);
            var titles=new[]{"Всички · "+entries.Length,"Локални · "+local,"LAN · "+(entries.Length-local)};
            for(int i=0;i<sources.Length;i++){
                sources[i].Visible=!browse;
                sources[i].Text=titles[i];sources[i].BackColor=i==sourceFilter?Color.FromArgb(222,233,255):soft;
                sources[i].ForeColor=i==sourceFilter?blue:ink;
            }
            activeLabel.Visible=!browse;
            if(loading==null){
                var offline=peers.Where(p=>p.Offline).Select(p=>p.Address.IsLoopback?"този компютър":p.Address.Authority).ToArray();
                activeLabel.Text=offline.Length>0?"Без връзка · "+string.Join(", ",offline):"За чата · "+(current.IsLoopback?"Този компютър":current.Authority);
                tips.SetToolTip(activeLabel,activeLabel.Text);
            }
            list.SetBounds(0,browse?54:92,738,host.Height-(browse?115:153));
            bool Installed(string id)=>profiles.Any(p=>p.Id.Equals(id,StringComparison.OrdinalIgnoreCase));
            string? custom=LibraryId(filter);
            add.Enabled=browse&&operation==null&&custom!=null&&!Installed(custom);
            add.Text=custom!=null&&Installed(custom)?"Инсталиран":"Добави по име";
            tips.SetToolTip(add,custom==null?"Въведи точно име, например llama3.2:1b":"Изтегли "+custom+" от Ollama");
            list.SuspendLayout();
            list.AutoScrollPosition=Point.Empty;
            while(list.Controls.Count>0)list.Controls[0].Dispose();
            var snapshot=capacity;
            int y=0;
            void Card(string id,string size,string purpose,Profile? profile,Uri address){
                if(!id.Contains(filter,StringComparison.OrdinalIgnoreCase)&&!purpose.Contains(filter,StringComparison.OrdinalIgnoreCase)&&
                   (browse||!address.Authority.Contains(filter,StringComparison.OrdinalIgnoreCase)))return;
                bool here=address==current;
                bool selected=here&&model.SelectedItem as string==id;
                var card=new Surface{Tint=selected?Color.FromArgb(232,243,255):soft};
                card.SetBounds(0,y,708,109);list.Controls.Add(card);y+=117;
                card.Paint+=(_,e)=>DrawBrand(e.Graphics,id,32,31,31);
                void TextLine(string text,int top,int width,int sizePx,bool bold,Color color){
                    var label=new Label{Text=text,UseMnemonic=false,BackColor=card.Tint,AutoEllipsis=true,ForeColor=color,Font=F(sizePx,bold),TextAlign=ContentAlignment.MiddleLeft};
                    label.SetBounds(60,top,width,25);card.Controls.Add(label);tips.SetToolTip(label,profile!=null&&top==54?text+"\n"+string.Join(" · ",jobs.Where(j=>profile.Fits(j)).Select(TitleOf)):text);
                }
                TextLine(id,5,335,17,true,ink);
                TextLine(size+(selected?"   ·   Избран за чата":here&&discovered.Contains(id)?"   ·   Нов":""),28,335,14,true,selected?blue:muted);
                TextLine(purpose,54,620,14,false,muted);
                var assessed=profile??OfferProfile(offers.First(o=>o.Id==id));
                if(!address.IsLoopback)TextLine("LAN  ·  "+address.Authority,78,620,14,true,Color.Teal);
                else TextLine("Този компютър"+(assessed.SD?"  ·  Stable Diffusion":"  ·  "+FitNote(assessed,snapshot)),78,620,14,true,Color.FromArgb(97,74,179));
                Button ActionButton(string text,int x,int w,Color color,Color tint){
                    var b=Btn(text);b.SetBounds(x,10,w,38);b.Font=F(14,true);b.ForeColor=color;b.BackColor=tint;
                    b.AccessibleName=text+" "+id+(here?"":" · "+address.Authority);card.Controls.Add(b);return b;
                }
                if(profile==null){
                    bool have=Installed(id);
                    var install=ActionButton(have?"✓  Инсталиран":"Инсталирай",543,148,Color.White,blue);
                    install.Enabled=!have;install.Click+=async(_,_)=>await Manage(id,false);
                }else if(!here&&!profile.SD){
                    if(profile.Text)ActionButton("Избери",406,84,blue,Color.White).Click+=async(_,_)=>await Connect(address,id);
                    ActionButton("Управлявай",499,192,Color.Teal,Color.White).Click+=async(_,_)=>await Connect(address,null);
                }else if(!profile.SD){
                    if(profile.Text&&!selected)ActionButton("Избери",406,84,blue,Color.White).Click+=(_,_)=>PickModel(id);
                    if(LibraryId(id)!=null)ActionButton("Обнови",495,88,blue,Color.White).Click+=async(_,_)=>await Manage(id,false);
                    ActionButton("Премахни",588,103,Color.Firebrick,Color.White).Click+=async(_,_)=>await Manage(id,true);
                }
            }
            if(browse){
                foreach(var item in offers.OrderByDescending(o=>snapshot.FitsMemory(OfferProfile(o))))Card(item.Id,"≈ "+item.Size,item.Purpose,null,current);
             }else foreach(var (address,p) in entries.Where(x=>sourceFilter==0||x.Address.IsLoopback==(sourceFilter==1))
                .OrderByDescending(x=>x.Address.IsLoopback).ThenBy(x=>x.Address.Authority)
                .ThenByDescending(x=>x.Address==current&&x.Model.Id==model.SelectedItem as string).ThenBy(x=>x.Model.Id)){
                var size=string.Join("  ·  ",new[]{p.Size,p.Bytes>0?ModelBytes(p.Bytes):""}.Where(x=>x!=""));
                Card(p.Id,size,ModelSkills(p),p,address);
            }
            if(y==0)list.Controls.Add(new Label{Text=filter!=""?browse?"Няма съвпадение. За друг модел въведи точното му име в Ollama.":"Няма съвпадение.":
                loading!=null?"Проверявам моделите…":sourceFilter==2?"Няма открити LAN модели. Добави сървър от „Сървър“.":"Няма открити модели. Стартирай Ollama и избери „Каталог“.",Font=F(16),ForeColor=muted,Bounds=new(12,28,680,80)});
            list.ResumeLayout();
        }
        query.TextChanged+=(_,_)=>DrawList();
        add.Click+=async(_,_)=>{if(LibraryId(query.Text) is string id)await Manage(id,false);};
        return showOffers=>{
            if(browse!=showOffers)query.Clear();
            browse=showOffers;
            field.Width=browse?550:726;query.Width=field.Width-59;
            query.PlaceholderText=browse?"Търси или въведи име от Ollama, например llama3.2:1b":"Търси сред инсталираните модели…";
            add.Visible=browse;
            if(operation==null)StatusLine(!browse?"„Избери“ сменя модела за чата. „Управлявай“ отваря моделите на другия сървър.":OnLan?"LAN · "+api.BaseAddress+" · Промените засягат избрания сървър":"Размерите са приблизителни. „Инсталирай“ започва изтеглянето веднага.");
            if(!browse&&(loading==null||loadedFor!=api.BaseAddress))_=LoadPeers();
            DrawList();
        };
    }
}
