using System.Net.Http.Json;
using System.Text.Json.Nodes;

partial class Pilot {
    sealed record Resident(string Name,long Size,long Video,long Expires);
    sealed record Capacity(LoadInfo Load,Resident[] Running,bool Hot=false){
        public static readonly Capacity Empty=new(LoadInfo.Unknown,[]);
        public Resident? Loaded(Profile p)=>Running.FirstOrDefault(x=>x.Name==p.Id&&x.Expires>Environment.TickCount64);
        public static long Estimate(Profile p)=>p.SD||p.Bytes<=0?0:(long)Math.Min(1024d*GiB,p.Bytes*1.2+768*MiB);
        public bool FitsMemory(Profile p)=>Load.Total==0||Loaded(p)!=null||Estimate(p)<=Load.Budget;
        public bool Pressure=>Load.Tight||Load.Primary is {Total:>=GiB,Used:not null,Free:<536870912};
        public Profile Choose(Profile preferred,IEnumerable<Profile> options,Job role){
            if(preferred.SD||FitsMemory(preferred))return preferred;
            var smaller=options.Where(p=>!p.SD&&p.Fits(role)&&p.Bytes>0&&p.Bytes<preferred.Bytes);
            return smaller.Where(FitsMemory).OrderByDescending(p=>p.Score(role)).ThenByDescending(p=>Loaded(p)!=null)
                .ThenBy(p=>p.Bytes).FirstOrDefault()??smaller.OrderBy(p=>p.Bytes).FirstOrDefault()??preferred;
        }
        public int Threads(int cores)=>Hot&&cores>=4?Math.Max(2,cores/2):0;
        public int IdleSeconds=>Load.Total>0&&Load.Free<GiB?0:Pressure?20:120;
        public void Configure(JsonObject body,int cores){
            body["keep_alive"]=IdleSeconds;
            if(Threads(cores)>0){
                body["options"]??=new JsonObject();
                body["options"]!["num_thread"]=Threads(cores);
            }
        }
        public static Resident[] Decode(JsonObject? ps){
            var list=new List<Resident>();
            if(ps?["models"] is JsonArray models)foreach(var m in models){
                if(m?["name"]?.ToString() is not string name)continue;
                long.TryParse(m["size"]?.ToString(),out var bytes);
                long.TryParse(m["size_vram"]?.ToString(),out var video);
                double ttl=20000;
                if(DateTimeOffset.TryParse(m["expires_at"]?.ToString(),out var expiry))
                    ttl=Math.Clamp((expiry-DateTimeOffset.UtcNow).TotalMilliseconds,0,ttl);
                list.Add(new(name,bytes,video,Environment.TickCount64+(long)ttl));
            }
            return list.ToArray();
        }
    }

    readonly Hardware hardware=new();
    readonly System.Windows.Forms.Timer resourceClock=new(){Interval=3000};
    readonly Button resourceBar=new(){Dock=DockStyle.Bottom,Height=27,Cursor=Cursors.Hand,FlatStyle=FlatStyle.Flat,
        BackColor=Color.White,ForeColor=Color.Teal,Font=F(13,true),Text="Ресурси · измервам…",AutoEllipsis=true};
    volatile Capacity capacity=Capacity.Empty;
    volatile Resident[] resident=[];
    bool sampling;
    int hotSamples;
    long nextResident;
    Action? refreshResources;
    string decision="";
    static string MemoryText(long? bytes)=>!bytes.HasValue?"—":bytes<GiB?$"{bytes/MiB} MiB":$"{(double)bytes/GiB:0.0} GiB";
    static string Percent(int? n)=>n==null?"—":n+"%";
    static string BarText(LoadInfo l,bool compact){
        var g=l.Primary;
        string ram=l.Total==0?"—":compact?$"{(l.Total-l.Free)*100/l.Total}%":$"{(l.Total-l.Free)/(double)GiB:0.0}/{l.Total/(double)GiB:0.#} GiB";
        string video=g==null||g.Used==null||g.Total==0?"—":compact?$"{g.Used*100/g.Total}%":
            g.Total<GiB?$"{g.Used/MiB}/{g.Total/MiB} MiB":$"{g.Used/(double)GiB:0.0}/{g.Total/(double)GiB:0.#} GiB";
        return $"CPU {Percent(l.Cpu)}   ·   RAM {ram}   ·   GPU {Percent(g?.Busy)}   ·   VRAM {video}";
    }
    void DrawResources(){
        var l=capacity.Load;
        string full=BarText(l,false);
        var text=TextRenderer.MeasureText(full,resourceBar.Font).Width+18<resourceBar.Width?full:BarText(l,true);
        if(resourceBar.Text!=text)resourceBar.Text=text;
        resourceBar.ForeColor=capacity.Pressure?Color.Firebrick:capacity.Hot?Color.DarkGoldenrod:Color.Teal;
        tips.SetToolTip(resourceBar,full+"\nСвободна RAM · "+MemoryText(l.Free)+"\n"+l.Primary?.Name+
            " · Споделена памет "+MemoryText(l.Primary?.Shared)+"\nНатисни за моделите и прогнозата.");
        refreshResources?.Invoke();
    }
    void InitResources(){
        resourceBar.FlatAppearance.BorderSize=0;
        resourceBar.FlatAppearance.MouseOverBackColor=Color.FromArgb(235,249,247);
        resourceBar.Click+=(_,_)=>ShowResources();
        resourceBar.SizeChanged+=(_,_)=>DrawResources();
        resourceClock.Tick+=async(_,_)=>await SampleResources();
        Shown+=async(_,_)=>{resourceClock.Start();await SampleResources();};
        FormClosed+=(_,_)=>{StopMeter();resourceClock.Dispose();_ = Task.Run(hardware.Dispose);};
    }
    async Task SampleResources(){
        if(sampling||IsDisposed)return;
        sampling=true;
        try{
            var load=await Task.Run(hardware.Sample);
            if(IsDisposed||Disposing)return;
            hotSamples=load.Cpu>=85?Math.Min(3,hotSamples+1):load.Cpu<70?0:hotSamples;
            resourceClock.Interval=WindowState==FormWindowState.Minimized&&active==null?15000:3000;
            capacity=new(load,resident,hotSamples>=2);
            DrawResources();
            _=AutoBenchmark();
            if(Environment.TickCount64<nextResident)return;
            nextResident=Environment.TickCount64+15000;
            using var timeout=new CancellationTokenSource(1000);
            var client=api;
            var loaded=Capacity.Decode(await client.GetFromJsonAsync<JsonObject>("api/ps",timeout.Token));
            if(client!=api)return;
            resident=loaded;
            capacity=capacity with{Running=resident};
            if(!IsDisposed&&!Disposing)refreshResources?.Invoke();
        }catch(Exception e)when(e is OperationCanceledException or HttpRequestException or System.Text.Json.JsonException or InvalidOperationException or IOException){}
        finally{sampling=false;}
    }
    string SelectForLoad(string requested,Job role){
        var p=profiles.Find(x=>x.Id==requested);
        decision="";
        if(OnLan||p==null||p.SD)return requested;
        var selected=InAuto?capacity.Choose(p,RegularModels,role):p;
        if(selected!=p)decision=$"AUTO · {p.Id} → {selected.Id} · ограничена памет";
        if(!capacity.FitsMemory(selected))decision+=(decision==""?"":"\n")+"Възможен недостиг на памет за "+selected.Id+" · прогноза "+MemoryText(Capacity.Estimate(selected));
        return selected.Id;
    }
    void ShowResources(){
        using var form=new Form{Text="LocalPilot · Ресурси",Icon=Icon,StartPosition=FormStartPosition.CenterParent,
            ClientSize=new Size(780,510),MinimumSize=new Size(720,460),BackColor=Color.White,Font=F(15),ShowInTaskbar=false,Padding=new Padding(24)};
        Label Line(int h,int size,Color color)=>new(){Dock=DockStyle.Top,Height=h,ForeColor=color,Font=F(size,true),TextAlign=ContentAlignment.MiddleLeft};
        var header=Line(45,21,ink);header.Text="Системни ресурси";
        var overview=Line(38,15,Color.Teal);
        var info=Line(84,14,muted);
        var policy=Line(68,14,ink);
        var foot=Line(70,13,muted);foot.Dock=DockStyle.Bottom;
        foot.Text="Оценка за Ollama · размер на модела × 1,2 + 768 MiB. Контекстът и драйверът влияят на реалното потребление. Споделената видеопамет вече е част от RAM. Натоварването на GPU е за най-заетия двигател.";
        var list=new ListView{Dock=DockStyle.Fill,View=View.Details,FullRowSelect=true,BorderStyle=BorderStyle.None,ForeColor=ink};
        list.Columns.Add("Модел",210);list.Columns.Add("Прогноза",115);list.Columns.Add("Зареден",105);list.Columns.Add("В GPU",100);list.Columns.Add("Памет",140);
        form.Controls.AddRange([list,foot,policy,info,overview,header]);
        refreshResources=()=>{
            var c=capacity;var l=c.Load;
            overview.Text=BarText(l,false);
            info.Text="Свободна RAM · "+MemoryText(l.Free)+"     Бюджет за нов модел · "+MemoryText(l.Budget)+"\n"+
                (l.Primary==null?"Няма данни за видеокарта":l.Primary.Name+" · споделена "+MemoryText(l.Primary.Shared))+
                "\n"+(l.Devices.Length>1?"Други GPU · "+string.Join("   ",l.Devices.Where(x=>x!=l.Primary).Select(g=>g.Name+" "+Percent(g.Busy))):"");
            policy.Text=OnLan?"LAN · "+api.BaseAddress+" · CPU и RAM по-горе са на този компютър.":"AUTO · "+(c.Threads(Environment.ProcessorCount)>0?c.Threads(Environment.ProcessorCount)+" CPU нишки":"нишки по избор на Ollama")+
                " · освобождаване след "+c.IdleSeconds+" сек. без заявки\n"+decision;
            list.BeginUpdate();list.Items.Clear();
            foreach(var p in profiles.Where(p=>!p.SD)){
                var actual=c.Loaded(p);
                list.Items.Add(new ListViewItem(new[]{p.Id,p.Bytes==0?"—":MemoryText(Capacity.Estimate(p)),MemoryText(actual?.Size),MemoryText(actual?.Video),
                    actual!=null?"В паметта":OnLan?"LAN":p.Bytes==0||l.Total==0?"Неизвестно":c.FitsMemory(p)?"Вероятно стига":"Риск от недостиг"}){ForeColor=c.FitsMemory(p)?ink:Color.Firebrick});
            }
            list.EndUpdate();
        };
        try{refreshResources();form.ShowDialog(this);}finally{refreshResources=null;}
    }
}
