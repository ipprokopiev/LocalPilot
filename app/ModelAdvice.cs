using System.Globalization;

partial class Pilot {
    static Profile OfferProfile(ModelOffer item){
        string size=item.Size.Split('–')[^1];
        long bytes=(long)(double.Parse(size.Split(' ')[0].Replace(',','.'),CultureInfo.InvariantCulture)*(size.EndsWith("MB")?1e6:1e9));
        string id=item.Id;
        var caps=new HashSet<string>{id.StartsWith("embeddinggemma")?"embedding":"completion"};
        if(id.StartsWith("qwen3.5:")||id is "gemma3:4b" or "gemma3:12b")caps.Add("vision");
        if(id.StartsWith("qwen3.5:")||id.StartsWith("deepseek-r1:")||id=="gpt-oss:20b")caps.Add("thinking");
        if(id.StartsWith("qwen")||id.StartsWith("llama3.2:")||id=="gpt-oss:20b")caps.Add("tools");
        return new(id,"",id.Split(':')[1],caps,Bytes:bytes);
    }
    static string FitNote(Profile p,Capacity c){
        if(p.SD||p.Bytes<=0||c.Load.Total==0)return "Няма достатъчно данни";
        var estimate=Capacity.Estimate(p);
        var label=c.Loaded(p)!=null?"Зареден":estimate>c.Load.Budget?"Недостатъчна свободна памет":
            estimate<=(c.Load.Primary?.Free??0)-512*MiB?"Побира се във VRAM":"Побира се в паметта";
        return label+"  ·  ≈ "+MemoryText(estimate);
    }
    static Profile? BestFit(IEnumerable<Profile> choices,Job job,Capacity c,int threads){
        if(c.Load.Total==0||job==Job.Image)return null;
        double Score(Profile p){
            bool gpu=Capacity.Estimate(p)<=((c.Load.Primary?.Free??0)-512*MiB)||c.Loaded(p) is {Video:>0} running&&running.Video>=running.Size*.9;
            double target=gpu?12:threads>=12?6:threads>=6?3:1.5;
            if(job is Job.Chat or Job.Web or Job.PC)target=Math.Min(target,3);
            if(c.Hot&&!gpu||gpu&&c.Load.Primary?.Busy>=90)target*=.55;
            double size=p.Bytes/1e9;
            double cost=Math.Abs(Math.Log2(size/target))*13;
            if(size>target)cost+=Math.Min(60,(size-target)*6);
            return p.Score(job)*.65-cost+(gpu?16:0)+(c.Loaded(p)!=null?6:0);
        }
        return choices.Where(p=>!p.SD&&p.Bytes>0&&p.Fits(job)&&c.FitsMemory(p)&&!p.Id.Contains("ocr",StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(Score).ThenBy(p=>p.Id).FirstOrDefault();
    }
    static string CpuName(){
        try{return Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0","ProcessorNameString",null)?.ToString()?.Trim()??"CPU";}
        catch{return "CPU";}
    }
    void ShowAdvice(Form owner,Dictionary<Job,string> draft,Action redraw){
        using var d=new Sheet{Text="За моя компютър",Icon=Icon,ClientSize=new(774,Math.Min(685,Screen.FromControl(owner).WorkingArea.Height-35))};
        using var tips=new ToolTip();
        var area=new Panel{AutoScroll=true};area.SetBounds(23,65,730,d.ClientSize.Height-148);d.Controls.Add(area);
        Label Line(Control parent,string text,int x,int y,int width,int h,int size,bool bold=false){
            var label=new Label{Font=F(size,bold),Text=text,UseMnemonic=false,ForeColor=bold?ink:muted,AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft,BackColor=parent is Surface surface?surface.Tint:Color.White};
            label.SetBounds(x,y,width,h);tips.SetToolTip(label,text);parent.Controls.Add(label);return label;
        }
        Line(d,"За моя компютър",23,14,460,40,25,true);
        var refresh=Btn("Измери отново");refresh.SetBounds(560,14,185,40);
        var close=Btn("Затвори");close.SetBounds(25,d.ClientSize.Height-64,134,42);close.DialogResult=DialogResult.Cancel;d.CancelButton=close;
        var use=Btn("Предложи за AUTO");use.SetBounds(520,d.ClientSize.Height-64,225,42);use.BackColor=blue;use.ForeColor=Color.White;
        d.Controls.AddRange([refresh,close,use]);
        var proposed=new Dictionary<Job,string>();
        void Draw(){
            var c=capacity;var load=c.Load;var gpu=load.Primary;
            var options=offers.Where(o=>!profiles.Any(p=>p.Id.Equals(o.Id,StringComparison.OrdinalIgnoreCase))).Select(OfferProfile).ToList();
            int threads=Environment.ProcessorCount;
            proposed.Clear();area.AutoScrollPosition=Point.Empty;
            while(area.Controls.Count>0)area.Controls[0].Dispose();
            var card=new Surface();card.SetBounds(0,0,701,111);area.Controls.Add(card);
            Line(card,$"{CpuName()}   ·   {threads} логически процесора   ·   CPU {Percent(load.Cpu)}",13,6,680,24,15,true);
            Line(card,$"RAM    {MemoryText(load.Free)} свободни от {MemoryText(load.Total)}     ·     Бюджет за модел {MemoryText(load.Budget)}",13,31,680,23,14);
            Line(card,(gpu?.Name??"Няма данни за GPU")+"   ·   "+(gpu==null?"—":gpu.Total<GiB?"Споделена RAM":$"VRAM {MemoryText(gpu.Used.HasValue?gpu.Free:null)} свободни от {MemoryText(gpu.Total)}"),13,54,680,23,14);
            Line(card,"Оценка за паметта според размера × 1,2 + 768 MiB. Скоростта зависи и от контекста.",13,77,680,24,14);
            Line(area,"Задача",0,121,205,27,15,true);
            Line(area,"Инсталирани",216,121,230,27,15,true);
            Line(area,"От каталога",463,121,225,27,15,true);
            int y=154;
            foreach(var job in jobs.Where(j=>j!=Job.Image)){
                var writer=job==Job.Reviewer?profiles.Find(p=>p.Id==proposed.GetValueOrDefault(Job.Code)):null;
                var installed=BestFit(profiles.Where(p=>writer==null||p.Id!=writer.Id&&(writer.Digest==""||writer.Digest!=p.Digest)),job,c,threads);
                var offer=BestFit(options,job,c,threads);
                if(installed!=null)proposed[job]=installed.Id;
                Line(area,TitleOf(job),0,y,213,46,14,true);
                void OptionAt(Profile? p,int left){
                    var label=Line(area,p?.Id??"Няма подходящ",left,y,235,23,15,true);
                    label.ForeColor=p==null?muted:Color.Teal;
                    if(p!=null)Line(area,"≈ "+MemoryText(Capacity.Estimate(p))+(p.Code?" · код":p.Caps.Contains("thinking")?" · логика":p.Caps.Contains("vision")?" · снимки":" · текст"),left,y+22,235,22,13);
                }
                OptionAt(installed,216);OptionAt(offer,463);y+=49;
            }
            Line(area,"„Предложи за AUTO“ попълва само наличните модели в „По задача“. Прегледай ги и натисни „Запази“. Изтеглянето става отделно от каталога.",0,y,697,57,14);
            use.Enabled=proposed.Count>0;
        }
        refresh.Click+=async(_,_)=>{refresh.Enabled=false;await SampleResources();if(!d.IsDisposed){Draw();refresh.Enabled=true;}};
        use.Click+=(_,_)=>{foreach(var (job,id) in proposed)draft[job]=id;d.DialogResult=DialogResult.OK;};
        Draw();
        if(d.ShowDialog(owner)==DialogResult.OK)redraw();
    }
}
