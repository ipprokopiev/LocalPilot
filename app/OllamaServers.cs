using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

partial class Pilot {
    const string HomeOllama="http://127.0.0.1:11434/";
    static readonly HttpClient homeClient=OllamaHttp(new(HomeOllama));
    static HttpClient selectedApi=homeClient;
    static readonly AsyncLocal<HttpClient?> routineApi=new();
    static HttpClient api {get=>routineApi.Value??selectedApi;set=>selectedApi=value;}
    static bool OnLan=>api.BaseAddress is {} u&&!u.IsLoopback;
    static string ServerFile=>Path.Combine(root,"ollama-servers.json");
    sealed record ServerPrefs(string Active,string[] Recent);
    static string EndpointKey=>api.BaseAddress is {} u&&u.AbsoluteUri!=HomeOllama?
        "-"+Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(u.AbsoluteUri)))[..16]:"";
    static HttpClient OllamaHttp(Uri address)=>new(new SocketsHttpHandler{
        AllowAutoRedirect=false,UseProxy=false,UseCookies=false,ConnectTimeout=TimeSpan.FromSeconds(6)
    }){BaseAddress=address,Timeout=TimeSpan.FromMinutes(10)};
    static Uri OllamaAddress(string value){
        string raw=value.Trim();
        if(!raw.Contains("://"))raw="http://"+raw;
        if(!Uri.TryCreate(raw,UriKind.Absolute,out var uri)||uri.Scheme is not ("http" or "https")||
            uri.UserInfo!=""||uri.Query!=""||uri.Fragment!=""||uri.AbsolutePath!="/"||
            raw.Contains('\\')||raw.Contains('%')||uri.Port==0)
            throw new InvalidDataException("Въведи адрес без път или парола, например 192.168.1.25:11434.");
        string host=uri.IdnHost;
        if(host=="localhost")host="127.0.0.1";
        if(!IPAddress.TryParse(host,out var ip))throw new InvalidDataException("Използвай локален IP адрес или localhost.");
        if(ip.IsIPv4MappedToIPv6)ip=ip.MapToIPv4();
        var bytes=ip.GetAddressBytes();
        bool lan=bytes.Length==4?PrivateV4(bytes):(bytes[0]&254)==252;
        if(!IPAddress.IsLoopback(ip)&&!lan)throw new InvalidDataException("Разрешени са само адреси от частна мрежа и този компютър.");
        string authority=raw[(raw.IndexOf("://",StringComparison.Ordinal)+3)..].TrimEnd('/');
        int port=authority.LastIndexOf(':')>authority.LastIndexOf(']')?uri.Port:11434;
        return new UriBuilder(uri.Scheme,ip.ToString(),port).Uri;
    }
    static ServerPrefs ServerSettings(){
        try{
            var saved=JsonSerializer.Deserialize<ServerPrefs>(File.ReadAllText(ServerFile))!;
            return new(OllamaAddress(saved.Active).AbsoluteUri,saved.Recent.Select(s=>OllamaAddress(s).AbsoluteUri)
                .Where(s=>s!=HomeOllama).Distinct().Take(12).ToArray());
        }catch{return new(HomeOllama,[]);}
    }
    static void LoadServer(){
        var url=ServerSettings().Active;
        try{url=Access()?.Server??url;}catch(InvalidDataException e){Diagnostics.Error("models.config",e);}
        if(api.BaseAddress?.AbsoluteUri==url)return;
        if(api!=homeClient)api.Dispose();
        api=url==HomeOllama?homeClient:OllamaHttp(new(url));
    }
    static async Task<int> ProbeServer(Uri target,CancellationToken cancel){
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(TimeSpan.FromSeconds(6));
        using var client=OllamaHttp(target);
        client.MaxResponseContentBufferSize=4*1024*1024;
        var response=await client.GetFromJsonAsync<JsonObject>("api/tags",limit.Token);
        if(response?["models"] is not JsonArray list||list.Any(x=>x?["name"]?.GetValue<string>() is not {Length:>0}))
            throw new InvalidDataException("Сървърът не върна списък с модели на Ollama.");
        return list.Count;
    }
    void ShowEndpoint(){
        Text="LocalPilot "+InstalledVersion.ToString(3)+(OnLan?"   ·   LAN  "+api.BaseAddress!.Authority:"");
        tips.SetToolTip(reload,"Обнови моделите · "+api.BaseAddress);
    }
    async Task ActivateServer(Uri next,string[] recent){
        if(scanning||active!=null||watchStop!=null||scheduleStop!=null)
            throw new InvalidOperationException("Изчакай текущата задача или индексиране да завърши.");
        Directory.CreateDirectory(root);
        if(Access() is {} restriction && new Uri(restriction.Server)!=next)throw new InvalidOperationException("Смени ограничението чрез „Избор на модели“.");
        var stored=new ServerPrefs(next.AbsoluteUri,recent.Prepend(next.AbsoluteUri)
            .Where(s=>s!=HomeOllama).Distinct().Take(12).ToArray());
        LocalStore.Write(ServerFile,stored);
        if(api.BaseAddress!=next){
            var old=api;
            api=next.AbsoluteUri==HomeOllama?homeClient:OllamaHttp(next);
            if(old!=homeClient)old.Dispose();
            profiles.Clear();discovered.Clear();firstScan=true;
            preferred=AutoId;lastManual="";model.Items.Clear();
            assignments.Clear();sdEnabled=false;ReadAssignments();
            resident=[];nextResident=0;decision="";
            ShowEndpoint();Remember();
        }
        await RefreshProfiles(true);
    }
    bool ServerDialog(Form parent){
        using var d=new Sheet{Text="Връзка с Ollama",Icon=Icon,ClientSize=new(580,586)};
        Label Line(string label,int y,int height,int size,bool bold=false){
            var l=new Label{Text=label,Bounds=new(26,y,528,height),Font=F(size,bold),ForeColor=bold?ink:muted,UseMnemonic=false};
            d.Controls.Add(l);return l;
        }
        Line("Сървър на Ollama",19,35,23,true);
        Line("Активен адрес  ·  "+api.BaseAddress,58,27,15);
        var recent=ServerSettings().Recent.ToList();
        var field=new ComboBox{Font=F(17),Bounds=new(26,98,397,34),AccessibleName="Адрес на Ollama",MaxLength=180};
        field.Items.Add(HomeOllama);field.Items.AddRange(recent.ToArray());field.Text=api.BaseAddress!.AbsoluteUri;
        var local=Btn("Този компютър");local.SetBounds(432,94,122,38);local.Font=F(14,true);
        Line("Например 192.168.1.25:11434  ·  HTTP или HTTPS",142,27,14);
        var test=Btn("Провери връзката");test.SetBounds(26,176,179,40);
        var forget=Btn("Забрави адреса");forget.SetBounds(212,176,158,40);
        var result=Line("",229,54,15);
        var scan=Btn("Търси пак");scan.SetBounds(379,176,175,40);scan.ForeColor=blue;
        var foundTitle=Line("Ollama в локалната мрежа",282,26,15,true);
        var foundList=new FlowLayoutPanel{Bounds=new(26,311,528,117),AutoScroll=true,WrapContents=false,FlowDirection=FlowDirection.TopDown};
        d.Controls.AddRange([scan,foundList]);
        Line("Избирай доверен сървър. Той ще получава заявки, история, спомени и откъси от файлове, използвани от AI. HTTP е без шифроване. Задачите по график остават на този компютър.",440,76,15);
        var cancel=Btn("Откажи");cancel.SetBounds(263,527,117,41);cancel.DialogResult=DialogResult.Cancel;
        var save=Btn("Свържи и запази");save.SetBounds(390,527,164,41);save.BackColor=blue;save.ForeColor=Color.White;
        d.Controls.AddRange([field,local,test,forget,cancel,save]);d.CancelButton=cancel;d.AcceptButton=test;
        using var stop=new CancellationTokenSource();
        bool committing=false;
        d.FormClosing+=(_,e)=>{if(committing)e.Cancel=true;else stop.Cancel();};
        void Changed(){
            result.Text="";forget.Enabled=recent.Contains(field.Text)&&field.Text!=api.BaseAddress!.AbsoluteUri;
        }
        field.TextChanged+=(_,_)=>Changed();Changed();
        local.Click+=(_,_)=>field.Text=HomeOllama;
        forget.Click+=(_,_)=>{
            string address=field.Text;recent.Remove(address);field.Items.Remove(address);
            field.Text=api.BaseAddress!.AbsoluteUri;result.Text="Адресът ще се премахне при запазване.";
        };
        CancellationTokenSource? discovery=null;
        async Task Search(){
            if(discovery!=null){discovery.Cancel();return;}
            using var run=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
            discovery=run;
            while(foundList.Controls.Count>0)foundList.Controls[0].Dispose();
            scan.Text="Спри търсенето";
            foundTitle.Text="Търся Ollama в локалната мрежа…";
            try{
                var hosts=await Task.Run(NearbyOllama,run.Token);
                var progress=new Progress<(Uri Server,int Count)>(hit=>{
                    if(d.IsDisposed||discovery!=run||run.IsCancellationRequested)return;
                    var entry=Btn(hit.Server.Authority+"     ·     "+hit.Count+" модела");
                    entry.TextAlign=ContentAlignment.MiddleLeft;entry.Padding=new Padding(12,0,0,0);
                    entry.SetBounds(0,0,490,40);entry.ForeColor=Color.Teal;
                    entry.Click+=(_,_)=>{field.Text=hit.Server.AbsoluteUri;result.Text="Избран адрес · натисни „Свържи и запази“.";};
                    foundList.Controls.Add(entry);
                });
                await DiscoverOllama(hosts,(uri,count)=>((IProgress<(Uri,int)>)progress).Report((uri,count)),run.Token);
                await Task.Yield();
                if(!stop.IsCancellationRequested)foundTitle.Text=foundList.Controls.Count==0?
                    "Няма открит сървър. Провери OLLAMA_HOST и порт 11434.":"Намерени сървъри · "+foundList.Controls.Count;
            }catch(OperationCanceledException){if(!stop.IsCancellationRequested)foundTitle.Text="Търсенето е спряно.";}
            catch(Exception){if(!stop.IsCancellationRequested)foundTitle.Text="Не успях да проверя мрежата. Въведи адрес ръчно.";}
            finally{discovery=null;if(!d.IsDisposed)scan.Text="Търси пак";}
        }
        d.Shown+=async(_,_)=>await Search();
        scan.Click+=async(_,_)=>await Search();
        async Task Connect(bool apply){
            foreach(var c in new Control[]{test,save,local,field,forget,foundList})c.Enabled=false;
            result.Text="Проверявам връзката…";result.ForeColor=muted;
            try{
                var next=OllamaAddress(field.Text);
                int count=apply&&next.AbsoluteUri==HomeOllama?0:await ProbeServer(next,stop.Token);
                if(stop.IsCancellationRequested)return;
                result.Text=$"Успешна връзка · {count} модела · {next.Authority}";result.ForeColor=Color.Teal;
                if(!apply)return;
                committing=true;cancel.Enabled=false;
                await ActivateServer(next,recent.ToArray());
                committing=false;d.DialogResult=DialogResult.OK;
            }catch(Exception e){
                if(stop.IsCancellationRequested)return;
                result.ForeColor=Color.Firebrick;
                result.Text=e is OperationCanceledException or HttpRequestException?
                    "Няма връзка. Провери адреса, порта, достъпа от LAN и защитната стена.":Clip(e.Message,110);
            }finally{
                committing=false;
                if(!stop.IsCancellationRequested&&!d.IsDisposed){
                    foundList.Enabled=test.Enabled=save.Enabled=local.Enabled=field.Enabled=cancel.Enabled=true;
                    forget.Enabled=recent.Contains(field.Text)&&field.Text!=api.BaseAddress!.AbsoluteUri;
                }
            }
        }
        var choose=Btn("Избор на модели");choose.SetBounds(26,527,209,41);d.Controls.Add(choose);
        choose.Click+=async(_,_)=>{
            if(committing)return;
            try{
                choose.Enabled=false;save.Enabled=false;
                await ModelAccessDialog(d,OllamaAddress(field.Text),stop.Token);
            }catch(Exception e){if(!d.IsDisposed)result.Text=Clip(e.Message,124);}
            finally{if(!d.IsDisposed)choose.Enabled=save.Enabled=true;}
        };
        test.Click+=async(_,_)=>await Connect(false);
        save.Click+=async(_,_)=>await Connect(true);
        return d.ShowDialog(parent)==DialogResult.OK;
    }
}
