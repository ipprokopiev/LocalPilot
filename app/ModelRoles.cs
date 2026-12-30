using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

partial class Pilot {
    enum Job { Chat, Reason, Code, PC, Web, Summary, Translate, Vision, Image, Reviewer }
    static readonly string[] Names={"Лесни въпроси","Сложни задачи","Програмиране и .exe","Управление на компютъра","Браузър и търсене","Обобщаване на текст","Превод","Анализ на снимки","Генериране на снимки","Проверка и поправки"};
    static string TitleOf(Job j)=>Names[(int)j];
    static readonly Job[] jobs=Enum.GetValues<Job>();
    const string sdPrefix="SD • ";
    record Profile(string Id,string Digest,string Size,HashSet<string> Caps,bool SD=false,long Bytes=0){
        public bool Text=>Caps.Contains("completion");
        public bool Code=>Text&&(Caps.Contains("insert")||Regex.IsMatch(Id,@"(?i)coder|codellama|codegemma|starcoder|devstral|codestral|codeqwen"));
        public double Weight=>double.TryParse(Size.TrimEnd('B','b'),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out double n)?n:0;
        public bool Fits(Job job)=>Id.StartsWith("translategemma:",StringComparison.OrdinalIgnoreCase)?job==Job.Translate&&Text:job switch{
            Job.Vision=>Text&&Caps.Contains("vision"),
            Job.Image=>SD,
            _=>Text
        };
        public int Score(Job job){
            bool think=Caps.Contains("thinking"),tools=Caps.Contains("tools");
            return job switch {
                Job.Code or Job.Reviewer=>Code?100:think?30:10,
                Job.Reason=>think?100:Code?20:30,
                Job.PC or Job.Web=>(tools?70:0)+(Code?0:15)+(think?3:0),
                Job.Summary or Job.Translate=>(Code?0:40)+(think?10:0),
                Job.Chat=>(Code?0:30)+(think?0:10),
                _=>0
            };
        }
    }
    List<Profile> profiles=new();
    Dictionary<Job,string> assignments=new();
    readonly Button settingsKey=Btn("Настройки");
    readonly System.Windows.Forms.Timer detect=new(){Interval=5 * 60 * 1000};
    readonly HashSet<string> discovered=new();
    string mapFile=>Path.Combine(root,"model-roles"+EndpointKey+".json");
    string? assignedName;
    const string AutoId="AUTO";
    string lastManual="";
    bool InAuto=>model.SelectedItem as string==AutoId;
    string Unavailable(Job role){
        if(!InAuto&&model.SelectedItem is string id){
            if(!profiles.Any(p=>p.Id==id))return "Моделът "+id+" вече не е наличен. Избери друг модел или AUTO от менюто над чата.";
            return id+" не поддържа задачата „"+TitleOf(role)+"“. Избери съвместим модел или AUTO от менюто над чата.";
        }
        return role==Job.Image?ImageHelp:role==Job.Vision?"Липсва модел за анализ на снимки.":"Няма съвместим модел. Стартирай Ollama и натисни ↻.";
    }
    bool scanning,dialogOpen,firstScan=true,sdEnabled;
    const string sdFlag="StableDiffusionEnabled";
    static readonly HttpClient sdApi=new(new HttpClientHandler{AllowAutoRedirect=false,UseProxy=false}){BaseAddress=new Uri("http://127.0.0.1:7860/sdapi/v1/"),Timeout=TimeSpan.FromMinutes(10)};
    void ReadAssignments(){
        try{
            if(File.Exists(mapFile)){
                var json=JsonNode.Parse(File.ReadAllText(mapFile))!.AsObject();
                sdEnabled=json[sdFlag]?.GetValue<bool>()??false;
                json.Remove(sdFlag);
                assignments=json.Deserialize<Dictionary<Job,string>>()??new();
            }
        }
        catch(Exception){status.Text="Не успях да прочета избора на модели.";}
    }
    void InitAssignments(){
        ReadAssignments();LoadComfy();
        settingsKey.ForeColor=blue;
        settingsKey.Click+=async(_,_)=>await OpenSettings();
        detect.Tick+=async(_,_)=>{if(active==null&&!dialogOpen&&!modelsMenu.Visible)await RefreshProfiles(false);};
        FormClosed+=(_,_)=>detect.Dispose();
    }
    void SaveRoles(Dictionary<Job,string> values,bool enableImages){
        Directory.CreateDirectory(root);
        var json=JsonSerializer.SerializeToNode(values)!.AsObject();
        json[sdFlag]=enableImages;
        File.WriteAllText(mapFile+".tmp",json.ToJsonString());
        File.Move(mapFile+".tmp",mapFile,true);assignments=values;sdEnabled=enableImages;
        if(!sdEnabled)profiles.RemoveAll(p=>p.SD);
    }
    Profile? Recommend(Job role)=>RegularModels.Where(p=>p.Fits(role)).OrderByDescending(p=>p.Score(role))
        .ThenBy(p=>role is Job.Chat or Job.PC or Job.Web?(p.Weight==0?999:p.Weight):-p.Weight).ThenBy(p=>p.Id).FirstOrDefault();
    string ReviewerFor(string writer){
        if(!InAuto)return writer;
        var setting=assignments.GetValueOrDefault(Job.Reviewer,"auto");
        if(setting=="off")return writer;
        if(setting=="main")setting=lastManual;
        var digest=profiles.Find(p=>p.Id==writer)?.Digest;
        var candidates=RegularModels.Where(p=>p.Fits(Job.Reviewer)&&p.Id!=writer&&
            (string.IsNullOrEmpty(digest)||p.Digest!=digest));
        var preferred=setting!="auto"?candidates.FirstOrDefault(p=>p.Id==setting):
            candidates.OrderByDescending(p=>p.Score(Job.Reviewer)).ThenByDescending(p=>p.Weight).ThenBy(p=>p.Id).FirstOrDefault();
        return preferred==null?writer:OnLan?preferred.Id:capacity.Choose(preferred,RegularModels,Job.Reviewer).Id;
    }
    string? Pick(Job role){
        if(role==Job.Image&&!sdEnabled)return null;
        if(!InAuto)return profiles.Find(p=>p.Id==model.SelectedItem as string&&p.Fits(role))?.Id;
        var setting=assignments.GetValueOrDefault(role,role==Job.Chat?"main":"auto");
        if(setting=="main")setting=lastManual;
        var entry=RegularModels.FirstOrDefault(p=>p.Id==setting&&p.Fits(role));
        if(entry!=null)return entry.Id;
        return Recommend(role)?.Id;
    }
    async Task<Profile> InspectModel(JsonNode tag,CancellationToken ct,HttpClient? source=null){
        var id=tag["name"]!.ToString();var hash=tag["digest"]?.ToString()??"";
        var size=tag["details"]?["parameter_size"]?.ToString()??"";
        long.TryParse(tag["size"]?.ToString(),out var bytes);
        var known=source==null?profiles.Find(p=>p.Id==id&&p.Digest==hash&&p.Caps.Count>0):null;
        if(known!=null)return known;
        try{
            using var res=await (source??api).PostAsJsonAsync("api/show",new{model=id},ct);
            res.EnsureSuccessStatusCode();
            var data=await res.Content.ReadFromJsonAsync<JsonObject>(ct);
            var caps=data?["capabilities"]?.AsArray().Select(c=>c!.ToString()).ToHashSet()??new();
            if(data?["remote_model"]!=null||data?["remote_host"]!=null)caps=["cloud"];
            return new(id,hash,size,caps,Bytes:bytes);
        }catch{return new(id,hash,size,new(),Bytes:bytes);}
    }
    async Task<List<Profile>> ImageProfiles(){
        using var limit=new CancellationTokenSource(1700);
        try{
            var result=await sdApi.GetFromJsonAsync<JsonArray>("sd-models",limit.Token);
            return result!.Where(x=>x?["title"]!=null).Select(x=>new Profile(sdPrefix+x!["title"],x["hash"]?.ToString()??"","",["image"],true)).ToList();
        }catch{return [];}
    }
    async Task RefreshProfiles(bool manual,bool required=false){
        if(scanning||active!=null){
            if(required)throw new IOException("Изчакай текущата проверка и натисни „Обнови“.");
            return;
        }
        scanning=true;
        if(manual){send.Enabled=reload.Enabled=settingsKey.Enabled=false;}
        try{
            using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var images=sdEnabled?ImageProfiles():null;
            var tags=(await api.GetFromJsonAsync<JsonObject>("api/tags",limit.Token))!["models"]!.AsArray();
            var restriction=Access();
            var tasks=tags.Where(t=>t?["name"]!=null&&Allowed(restriction,api.BaseAddress!,t["name"]!.ToString())&&!t["name"]!.ToString().Contains("cloud",StringComparison.OrdinalIgnoreCase)).Select(t=>InspectModel(t!,limit.Token));
            var fresh=(await Task.WhenAll(tasks)).Where(p=>!p.Caps.Contains("cloud")).ToList();
            if(images!=null){var found=await images;if(sdEnabled)fresh.AddRange(found);}
            if(IsDisposed||active!=null||modelsMenu.Visible||limit.IsCancellationRequested){
                if(required)throw new IOException("Списъкът не е потвърден. Натисни „Обнови“.");
                return;
            }
            if(!firstScan&&!manual&&fresh.Count==profiles.Count&&fresh.All(p=>profiles.Any(old=>old.Id==p.Id&&old.Digest==p.Digest&&old.Caps.SetEquals(p.Caps))))return;
            if(!firstScan)foreach(var p in fresh.Where(n=>!profiles.Any(old=>old.Id==n.Id&&old.Digest==n.Digest)))discovered.Add(p.Id);
            var inventory=Path.Combine(root,"known-models"+EndpointKey+".json");
            try{
                Directory.CreateDirectory(root);
                if(firstScan&&File.Exists(inventory)){
                    var previousList=JsonSerializer.Deserialize<string[]>(File.ReadAllText(inventory))??[];
                    foreach(var p in fresh)if(!previousList.Contains(p.Id+"@"+p.Digest))discovered.Add(p.Id);
                }
                File.WriteAllText(inventory,JsonSerializer.Serialize(fresh.Select(x=>x.Id+"@"+x.Digest)));
            }catch(IOException){}catch(JsonException){}
            firstScan=false;profiles=fresh;
            discovered.RemoveWhere(id=>!profiles.Any(p=>p.Id==id));
            settingsKey.Text=discovered.Count==0?"Настройки":"Настройки · "+discovered.Count;
            var names=profiles.Where(p=>p.Text).OrderByDescending(p=>p.Id.StartsWith("gemma4")).Select(p=>p.Id).ToArray();
            string previous=model.SelectedItem as string??preferred;
            if(restriction!=null&&!names.Contains(previous))previous=AutoId;
            if(restriction!=null&&!names.Contains(lastManual))lastManual="";
            if(previous==""&&names.Length>0)previous=names[0];
            if(previous!=AutoId)lastManual=previous;
            if(lastManual==""&&names.Length>0)lastManual=names[0];
            model.Items.Clear();model.Items.Add(AutoId);model.Items.AddRange(names);
            if(previous.Length>0&&!model.Items.Contains(previous))model.Items.Add(previous);
            if(previous.Length>0)model.SelectedItem=previous;
            if(names.Length==0&&manual)Say("OLLAMA","Няма модел за чат на сървъра. Провери „Настройки“.");
            if(discovered.Count>0)status.Text="Нови модели • "+string.Join(", ",discovered)+"  →  Настройки";
        }catch(Exception e){if(required)throw;if(manual&&!IsDisposed)Say("OLLAMA","Провери връзката с "+api.BaseAddress+" в Настройки → Сървър. "+e.Message);}
        finally{scanning=false;if(!IsDisposed){SyncPicker();if(manual)reload.Enabled=send.Enabled=settingsKey.Enabled=true;}}
    }
    static bool ImageRequest(string q)=>Regex.IsMatch(q,@"(?i)^/(?:image|comfy|img2img)\b|^(?:нарисувай|генерирай|създай|направи|искам|можеш ли да (?:създадеш|направиш|генерираш))\s+(?:ми\s+)?(?:(?:един|една|едно|нова|ново|реалистична|красива)\s+)?(?:снимка|картинка|изображение|илюстрация|рисунка|лого|плакат|портрет)\b|^нарисувай\b");
    Job Classify(string q,bool search){
        bool Has(string pattern)=>Regex.IsMatch(q,pattern,RegexOptions.IgnoreCase);
        if(search)return Job.Web;
        if(photo!=null)return Job.Vision;
        if(IsWebRequest(q)||(!split.Panel2Collapsed&&ParseWeb(q)!=null&&!WantsExe(q)))return Job.Web;
        if(WantsExe(q))return Job.Code;
        if(ImageRequest(q))return Job.Image;
        if(agent.Checked&&Has(@"^(?:отвори|затвори|създай файл|прочети|запиши|редактирай|покажи|стартирай|включи|изключи|изброй|направи файл)\b"))return Job.PC;
        if(Has(@"^(/code\b)|\b(код|кодът|кода|скрипт|функция|алгоритъм|python|javascript|typescript|html|css|java|sql|компил\w+|програмир\w+|debug|refactor|кодирай)\b|C#|C\+\+|\x60{3}"))return Job.Code;
        if(Has(@"^(/translate\b|преведи|превод|translate)"))return Job.Translate;
        if(Has(@"^(/summary\b|обобщи|резюмирай|направи резюме|summarize)"))return Job.Summary;
        if(Has(@"^(/think\b|анализирай|сравни|реши|докажи|обоснови|изчисли|разсъждавай|обясни подробно)|\b(математик\w+|стъпка по стъпка)\b")||q.Length>600)return Job.Reason;
        return agent.Checked?Job.PC:Job.Chat;
    }

    string ImageHelp=>comfy.Enabled?"В AUTO използвай /image или избери директно /comfy с описание.":!sdEnabled?"За генериране на снимки включи ComfyUI или „Stable Diffusion“ в „Настройки“ и натисни „Запази“.":"Няма достъпен генератор. За локални снимки стартирай Stable Diffusion WebUI (AUTOMATIC1111) с --api на 127.0.0.1:7860 и натисни ↻. Моделите с vision разчитат изображения.";
    record Option(string Key,string Label){public override string ToString()=>Label;}
    void ShowModels(){
        using var d=new Sheet{Text="Модели и задачи",Icon=Icon,ClientSize=new(795,Math.Min(715,Screen.FromControl(this).WorkingArea.Height-35))};
        using var info=new ToolTip();
        Label Caption(Control parent,string text,int x,int y,int width,int h,int size,bool title=false){
            var l=new Label{Text=text,UseMnemonic=false,Font=F(size,title),ForeColor=title?ink:muted,AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft};
            l.SetBounds(x,y,width,h);parent.Controls.Add(l);info.SetToolTip(l,text);return l;
        }
        Caption(d,"Настройки",28,16,142,40,25,true);
        var scheduleBtn=Btn("График");scheduleBtn.SetBounds(173,16,94,40);scheduleBtn.Click+=(_,_)=>ShowSchedules(d);d.Controls.Add(scheduleBtn);
        var skills=Btn("Умения");skills.SetBounds(275,18,100,39);skills.ForeColor=Color.FromArgb(100,50,175);skills.BackColor=Color.FromArgb(241,235,255);
        var advice=Btn("За моя компютър");advice.Text="Хардуер";advice.SetBounds(383,18,100,39);advice.ForeColor=Color.Teal;advice.BackColor=Color.FromArgb(223,246,241);
        var server=Btn(OnLan?"Сървър · LAN":"Сървър");server.SetBounds(577,18,145,39);
        server.ForeColor=blue;info.SetToolTip(server,"Ollama · "+api.BaseAddress);
        var mcp=Btn("MCP");mcp.SetBounds(490,18,80,39);mcp.ForeColor=Color.Teal;mcp.Click+=(_,_)=>ShowMcp(d);
        d.Controls.AddRange([skills,advice,mcp,server]);
        skills.Click+=(_,_)=>ShowSkills(d);
        var close=Btn("×");close.SetBounds(732,20,36,36);close.DialogResult=DialogResult.Cancel;close.AccessibleName="Затвори";
        var tabJobs=Btn("По задача");var tabModels=Btn( "Инсталирани · "+profiles.Count);
        tabJobs.SetBounds(365,66,123,40);tabModels.SetBounds(28,66,186,40);
        var tabOffers=Btn("＋ Каталог");tabOffers.SetBounds(221,66,137,40);d.Controls.Add(tabOffers);
        var form=new Panel{AutoScroll=true};form.SetBounds(29,119,738,d.ClientSize.Height-204);
        var catalog=new Panel{Bounds=form.Bounds};
        var cancel=Btn("Откажи");cancel.SetBounds(455,d.ClientSize.Height-66,130,43);cancel.DialogResult=DialogResult.Cancel;
        var apply=Btn("Запази");apply.SetBounds(596,d.ClientSize.Height-66,170,43);apply.BackColor=blue;apply.ForeColor=Color.White;
        var resetRoles=Btn("Автоматичен избор");resetRoles.SetBounds(28,d.ClientSize.Height-66,142,43);resetRoles.Text="Нулирай роли";
        var update=Btn("↻   Обнови");update.SetBounds(629,66,137,40);
        var sdSwitch=new CheckBox{Text="Stable Diffusion",Checked=sdEnabled,Font=F(16,true),ForeColor=ink,AutoSize=true};
        sdSwitch.Location=new Point(178,d.ClientSize.Height-57);
        var comfyKey=Btn("ComfyUI");comfyKey.SetBounds(335,d.ClientSize.Height-66,108,43);
        comfyKey.ForeColor=Color.FromArgb(95,58,200);comfyKey.BackColor=Color.FromArgb(241,235,255);
        d.Controls.Add(comfyKey);
        info.SetToolTip(sdSwitch,"След запазване LocalPilot ще проверява и локалния WebUI на порт 7860.");
        d.Controls.AddRange([tabJobs,tabModels,close,form,catalog,cancel,apply,resetRoles,update,sdSwitch]);d.CancelButton=cancel;
        var tabSearch=Btn("Търсачка");tabSearch.SetBounds(495,66,127,40);
        var searchPanel=new Panel{Bounds=form.Bounds,AutoScroll=true};
        d.Controls.AddRange([tabSearch,searchPanel]);
        Caption(searchPanel,"Търсачка по подразбиране",6,4,700,34,21,true);
        Caption(searchPanel,"Използва се от чата, „Търси ↗“, адресната лента и уеб агента във всички режими.",6,42,704,46,15);
        var selectedEngine=engine;
        var choices=new List<Button>();
        void Choose(SearchEngine option){
            selectedEngine=option;
            foreach(var button in choices){
                var item=(SearchEngine)button.Tag!;
                bool chosen=item==option;
                button.Text=(chosen?"✓    ":"      ")+item.Name+"     ·     "+new Uri(item.Home).Host;
                button.BackColor=chosen?Color.FromArgb(229,239,255):soft;
                button.ForeColor=chosen?blue:ink;
                button.AccessibleName=item.Name+(chosen?" • избрана":"");
            }
        }
        foreach(var option in engines){
            var button=Btn("");button.Tag=option;button.TextAlign=ContentAlignment.MiddleLeft;
            button.Padding=new(14,0,0,0);button.SetBounds(6,94+choices.Count*59,700,51);
            choices.Add(button);searchPanel.Controls.Add(button);
            button.Click+=(_,_)=>Choose(option);
        }
        Choose(engine);
        Caption(searchPanel,"Можеш да посочиш друга търсачка само за една заявка, например „Потърси в Google влакове до Варна“.",6,335,695,54,15);
        var draft=new Dictionary<Job,string>(assignments);
        var controls=new Dictionary<Job,ComboBox>();
        bool browsing=false;
        Action<bool> libraryView=null!;
        libraryView=SetupLibrary(d,catalog,info,draft,Draw,ServerChanged,count=>tabModels.Text="Инсталирани · "+count);
        void Switch(bool list,bool search=false,bool offersTab=false){
            browsing=offersTab;
            if(list)libraryView(browsing);
            form.Visible=!list&&!search;catalog.Visible=list;resetRoles.Visible=!list&&!search;
            searchPanel.Visible=search;comfyKey.Visible=sdSwitch.Visible=!search&&!list;update.Visible=!search;
            cancel.Text=list?"Затвори":"Откажи";apply.Visible=!list;cancel.Left=list?636:455;
            foreach(var b in new[]{tabModels,tabJobs,tabSearch,tabOffers}){
                bool selected=b==(search?tabSearch:offersTab?tabOffers:list?tabModels:tabJobs);
                b.BackColor=selected?Color.FromArgb(222,233,255):canvas;b.ForeColor=selected?Color.FromArgb(24,72,177):ink;
                b.AccessibleDescription=selected?"Избран раздел":"Раздел";
            }
        }
        tabOffers.Click+=(_,_)=>Switch(true,false,true);
        tabJobs.Click+=(_,_)=>Switch(false);tabModels.Click+=(_,_)=>Switch(true);tabSearch.Click+=(_,_)=>Switch(false,true);
        void Draw(){
            controls.Clear();
            form.AutoScrollPosition=Point.Empty;
            while(form.Controls.Count>0)form.Controls[0].Dispose();
            Caption(form,"Само за AUTO. „Основен“ е последният ръчно избран модел.",0,0,703,29,15);
            int y=35;
            foreach(var job in jobs.OrderBy(j=>j==Job.Reviewer?2.5:(double)j)){
                var rec=Recommend(job);
                string selection=draft.GetValueOrDefault(job,job==Job.Chat?"main":"auto");
                var box=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,FlatStyle=FlatStyle.Flat,Font=F(16),ForeColor=ink,BackColor=soft,DropDownWidth=460};
                box.Visible=false;
                box.Items.Add(new Option("auto",job==Job.Image&&comfy.Enabled?"Автоматично · ComfyUI · "+comfy.Model:job==Job.Reviewer?"Автоматично  ·  друг модел":rec==null?"Няма съвместим модел":"Автоматично  ·  "+rec.Id));
                if(job==Job.Image&&comfy.Enabled)box.Items.Add(new Option("comfy","ComfyUI · "+comfy.Model));
                if(job==Job.Reviewer)box.Items.Add(new Option("off","Използвай модела за програмиране"));
                else if(job is not (Job.Image or Job.Vision))box.Items.Add(new Option("main","Основен  ·  "+(lastManual==""?"няма":lastManual)));
                foreach(var p in profiles.Where(p=>p.Fits(job)))box.Items.Add(new Option(p.Id,p.Id));
                if(!box.Items.Cast<Option>().Any(x=>x.Key==selection))box.Items.Add(new Option(selection,"Липсва "+selection+"  →  "+(job==Job.Reviewer?"програмиращ модел":rec?.Id??"няма заместник")));
                box.SelectedItem=box.Items.Cast<Option>().First(x=>x.Key==selection);
                box.Enabled=box.Items.Count>1;
                box.SelectedIndexChanged+=(_,_)=>{if(box.SelectedItem is Option o)draft[job]=o.Key;};
                Caption(form,TitleOf(job),0,y,263,34,16,true);
                var selector=new Picker{Cursor=Cursors.Hand,AccessibleName=TitleOf(job),Enabled=box.Enabled};
                selector.SetBounds(271,y,425,40);
                void Display(){
                    if(box.SelectedItem is not Option o)return;
                    selector.Text=o.Label;
                    info.SetToolTip(selector,o.Label);
                    selector.Invalidate();
                }
                box.SelectedIndexChanged+=(_,_)=>Display();Display();
                selector.Click+=(_,_)=>{
                    var menu=new ModelMenu{AutoSize=false,Size=new Size(425,Math.Min(10+box.Items.Count*46,440))};
                    foreach(Option entry in box.Items){
                        var pick=new Choice(entry.Label,""){Checked=entry==box.SelectedItem as Option,Width=415};
                        pick.Click+=(_,_)=>{box.SelectedItem=entry;};
                        menu.Items.Add(pick);
                    }
                    menu.Closed+=(_,_)=>{selector.Expanded=false;selector.Invalidate();if(!d.IsDisposed)d.BeginInvoke((Action)menu.Dispose);};
                    selector.Expanded=true;selector.Invalidate();menu.Show(selector,0,42);
                };
                form.Controls.AddRange([box,selector]);controls[job]=box;y+=44;
            }
            var hint=Caption(form,"",0,y,698,58,14);
            void ShowHint(){
                hint.Text=comfy.Enabled?"ComfyUI · "+comfy.Model+" · /image за нова снимка и /img2img за редакция.":sdSwitch.Checked!=sdEnabled?
                    (sdSwitch.Checked?"Натисни „Запази“, за да проверя за Stable Diffusion на 127.0.0.1:7860.":"След запазване проверките за Stable Diffusion ще спрат."):
                    !sdEnabled?"Проверявам Ollama на всеки 5 минути. Проверките за Stable Diffusion са изключени.":
                    Recommend(Job.Image)==null?ImageHelp:"Използвай /image с описание за локално генериране на снимка.";
                info.SetToolTip(hint,hint.Text);
                update.Enabled=sdSwitch.Checked==sdEnabled&&!scanning;
            }
            EventHandler change=(_,_)=>ShowHint();
            sdSwitch.CheckedChanged+=change;
            hint.Disposed+=(_,_)=>sdSwitch.CheckedChanged-=change;
            ShowHint();
            if(catalog.Visible)libraryView(browsing);
        }
        comfyKey.Click+=(_,_)=>{ShowComfy(d);if(!comfy.Enabled&&draft.GetValueOrDefault(Job.Image)=="comfy")draft[Job.Image]="auto";Draw();};
        resetRoles.Click+=(_,_)=>{foreach(var box in controls.Values)box.SelectedIndex=0;};
        update.Click+=async(_,_)=>{update.Enabled=catalog.Enabled=sdSwitch.Enabled=apply.Enabled=false;
            try{await RefreshProfiles(true,true);if(!d.IsDisposed)Draw();}
            catch(Exception){if(!d.IsDisposed){libraryView(browsing);using var warning=DialogView(Notice.Error,"Няма връзка с Ollama","Провери адреса в „Сървър“ и опитай отново.","Затвори");warning.ShowDialog(d);}}
            finally{if(!d.IsDisposed)update.Enabled=catalog.Enabled=sdSwitch.Enabled=apply.Enabled=true;}};
        apply.Click+=(_,_)=>{
            try{SaveRoles(controls.ToDictionary(k=>k.Key,k=>((Option)k.Value.SelectedItem!).Key),sdSwitch.Checked);SaveEngine(selectedEngine);d.DialogResult=DialogResult.OK;}
            catch(Exception e){info.Show(e.Message,apply,0,-40,3000);}
        };
        advice.Click+=(_,_)=>ShowAdvice(d,draft,()=>{Draw();Switch(false);});
        server.Click+=(_,_)=>{
            if(scanning||active!=null)return;
            if(ServerDialog(d))ServerChanged();
        };
        void ServerChanged(){
            server.Text=OnLan?"Сървър · LAN":"Сървър";
            info.SetToolTip(server,"Ollama · "+api.BaseAddress);
            draft.Clear();foreach(var pair in assignments)draft[pair.Key]=pair.Value;
            sdSwitch.Checked=sdEnabled;
            Draw();Switch(true);
        }
        Draw();Switch(true);
        if(d.ShowDialog(this)==DialogResult.OK)status.Text="Настройките са запазени. Търсачка • "+engine.Name;
        discovered.Clear();settingsKey.Text="Настройки";
    }
    async Task MakeImage(string question,string id,CancellationToken ct){
        if(!sdEnabled)throw new InvalidOperationException(ImageHelp);
        var prompt=Regex.Replace(question,@"^/image\s*","",RegexOptions.IgnoreCase).Trim();
        if(prompt.Length==0){Say("LocalPilot","Добави описание след /image.");return;}
        using var res=await sdApi.PostAsJsonAsync("txt2img",new{prompt,steps=20,override_settings=new{sd_model_checkpoint=id[sdPrefix.Length..]},override_settings_restore_afterwards=true},ct);
        res.EnsureSuccessStatusCode();
        var result=await res.Content.ReadFromJsonAsync<JsonObject>(ct);
        var data=result?["images"]?[0]?.ToString()??throw new Exception("Липсва изображение в отговора.");
        var file=Path.Combine(dir,"Image-"+Guid.NewGuid().ToString("N")[..12]+".png");
        using var mem=new MemoryStream(Convert.FromBase64String(data.Split(',').Last()));
        using var img=Image.FromStream(mem);img.Save(file,System.Drawing.Imaging.ImageFormat.Png);
        Say("LocalPilot","Готово • "+file,Convert.ToBase64String(File.ReadAllBytes(file)));
        history.Add(new("user",question));history.Add(new("assistant",file));Persist();
    }
    async Task OpenSettings(){
            if(dialogOpen||active!=null)return;
            if(scanning){status.Text="Изчакай проверката на моделите да приключи.";return;}
            dialogOpen=true;
            try{
                var before=sdEnabled;
                ShowModels();
                if(before!=sdEnabled&&!IsDisposed)await RefreshProfiles(false);
            }
            catch(Exception e){Inform(e.Message,true);}finally{dialogOpen=false;}
    }
}





