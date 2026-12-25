partial class Pilot {
    Action<bool> SetupLibrary(Sheet d,Panel host,ToolTip tips,Dictionary<Job,string> draft,Action redraw){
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
        CancellationTokenSource? operation=null;
        void StatusLine(string text,bool error=false){
            note.Text=text;note.ForeColor=error?Color.Firebrick:muted;tips.SetToolTip(note,text);
        }
        stop.Click+=(_,_)=>{stop.Enabled=false;operation?.Cancel();};
        d.FormClosing+=(_,e)=>{
            if(operation!=null&&e.CloseReason==CloseReason.UserClosing){
                e.Cancel=true;d.DialogResult=DialogResult.None;
                StatusLine("Изчакай операцията да приключи или натисни „Спри“.");
            }
        };
        d.FormClosed+=(_,_)=>operation?.Cancel();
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
        void DrawList(){
            var filter=query.Text.Trim();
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
            void Card(string id,string size,string purpose,Profile? profile){
                if(!id.Contains(filter,StringComparison.OrdinalIgnoreCase)&&!purpose.Contains(filter,StringComparison.OrdinalIgnoreCase))return;
                bool selected=model.SelectedItem as string==id;
                var card=new Surface{Tint=selected?Color.FromArgb(232,243,255):soft};
                card.SetBounds(0,y,708,124);list.Controls.Add(card);y+=133;
                card.Paint+=(_,e)=>DrawBrand(e.Graphics,id,32,31,31);
                void TextLine(string text,int top,int width,int sizePx,bool bold,Color color){
                    var label=new Label{Text=text,UseMnemonic=false,BackColor=card.Tint,AutoEllipsis=true,ForeColor=color,Font=F(sizePx,bold),TextAlign=ContentAlignment.MiddleLeft};
                    label.SetBounds(60,top,width,25);card.Controls.Add(label);tips.SetToolTip(label,profile!=null&&top==65?text+"\n"+string.Join(" · ",jobs.Where(j=>profile.Fits(j)).Select(TitleOf)):text);
                }
                TextLine(id,10,335,17,true,ink);
                TextLine(size+(selected?"   ·   Избран за чата":discovered.Contains(id)?"   ·   Нов":""),35,335,14,true,selected?blue:muted);
                TextLine(purpose,65,620,14,false,muted);
                var assessed=profile??OfferProfile(offers.First(o=>o.Id==id));
                if(OnLan&&!assessed.SD)TextLine("LAN · "+api.BaseAddress,90,620,14,true,Color.Teal);
                else if(!assessed.SD)TextLine(FitNote(assessed,snapshot),90,620,14,true,snapshot.FitsMemory(assessed)?Color.Teal:Color.Firebrick);
                Button ActionButton(string text,int x,int w,Color color,Color tint){
                    var b=Btn(text);b.SetBounds(x,15,w,38);b.Font=F(14,true);b.ForeColor=color;b.BackColor=tint;
                    b.AccessibleName=text+" "+id;card.Controls.Add(b);return b;
                }
                if(profile==null){
                    bool have=Installed(id);
                    var install=ActionButton(have?"✓  Инсталиран":"Инсталирай",543,148,Color.White,blue);
                    install.Enabled=!have;install.Click+=async(_,_)=>await Manage(id,false);
                }else if(!profile.SD){
                    if(profile.Text&&!selected)ActionButton("Избери",406,84,blue,Color.White).Click+=(_,_)=>PickModel(id);
                    if(LibraryId(id)!=null)ActionButton("Обнови",495,88,blue,Color.White).Click+=async(_,_)=>await Manage(id,false);
                    ActionButton("Премахни",588,103,Color.Firebrick,Color.White).Click+=async(_,_)=>await Manage(id,true);
                }
            }
            if(browse){
                foreach(var item in offers.OrderByDescending(o=>snapshot.FitsMemory(OfferProfile(o))))Card(item.Id,"≈ "+item.Size,item.Purpose,null);
            }else foreach(var p in profiles.OrderByDescending(p=>discovered.Contains(p.Id)).ThenByDescending(p=>p.Id==model.SelectedItem as string).ThenBy(p=>p.Id)){
                var size=string.Join("  ·  ",new[]{p.Size,p.Bytes>0?ModelBytes(p.Bytes):""}.Where(x=>x!=""));
                Card(p.Id,size,ModelSkills(p),p);
            }
            if(y==0)list.Controls.Add(new Label{Text=filter!=""?browse?"Няма съвпадение. За друг модел въведи точното му име в Ollama.":"Няма съвпадение.":
                "Няма открити модели. Стартирай Ollama и избери „Каталог“.",Font=F(16),ForeColor=muted,Bounds=new(12,28,680,80)});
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
            if(operation==null)StatusLine(OnLan?"LAN · "+api.BaseAddress+" · Промените засягат избрания сървър.":browse?"Размерите са приблизителни. „Инсталирай“ започва изтеглянето веднага.":"Промените в Ollama и изборът за чата влизат в сила веднага.");
            DrawList();
        };
    }
}
