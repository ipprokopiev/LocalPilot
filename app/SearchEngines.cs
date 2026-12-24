using Microsoft.Web.WebView2.Core;
using System.Text.Json;
using Browser=Microsoft.Web.WebView2.WinForms.WebView2;

partial class Pilot {
    sealed record SearchEngine(string Id,string Name,string Home,string Path){
        public string Url(string query)=>Home+Path+Uri.EscapeDataString(query.Trim());
        public override string ToString()=>Name;
    }
    static readonly SearchEngine[] engines=[
        new("bing","Bing","https://www.bing.com/","search?q="),
        new("google","Google","https://www.google.com/","search?q="),
        new("duckduckgo","DuckDuckGo","https://duckduckgo.com/","?q="),
        new("brave","Brave Search","https://search.brave.com/","search?q=")
    ];
    SearchEngine engine=engines[0];
    static SearchEngine? EngineNamed(string? name){
        var key=name?.ToLowerInvariant() switch{"гугъл"=>"google","бинг"=>"bing","ddg"=>"duckduckgo",var s=>s};
        return engines.FirstOrDefault(e=>e.Id==key||e.Name.ToLowerInvariant()==key);
    }
    static bool EngineHost(string host)=>engines.Any(e=>{
        var domain=new Uri(e.Home).Host;
        if(domain.StartsWith("www."))domain=domain[4..];
        return host.Equals(domain,StringComparison.OrdinalIgnoreCase)||host.EndsWith("."+domain,StringComparison.OrdinalIgnoreCase);
    });
    void UseEngine(SearchEngine selected){
        engine=selected;
        tips.SetToolTip(web,"Търси с "+engine.Name);
        foreach(var tab in webTabs)tab.RefreshSearch();
    }
    void SaveEngine(SearchEngine selected){
        if(selected==engine)return;
        UseEngine(selected);Remember();
    }
    ToolStripMenuItem SearchMenu(){
        var menu=new ToolStripMenuItem("Търсачка");
        foreach(var e in engines){
            var item=new ToolStripMenuItem(e.Name){Tag=e};
            item.Click+=(_,_)=>{if(active==null&&!driving)SaveEngine(e);};
            menu.DropDownItems.Add(item);
        }
        menu.DropDownOpening+=(_,_)=>{
            foreach(ToolStripMenuItem item in menu.DropDownItems){
                item.Checked=Equals(item.Tag,engine);
                item.Enabled=active==null&&!driving;
            }
        };
        return menu;
    }
    const string ResultScript="""
    (()=>{
      const out=[];
      for(const a of document.querySelectorAll('a[href]')){
        if(!a.getClientRects().length||getComputedStyle(a).visibility!=='visible')continue;
        const heading=a.querySelector('h3,h2,.title,.t');
        if(!heading&&!a.matches('[data-testid=result-title-a],.result__a,.result-header,.heading-serpresult,.snippet-title,li.b_algo h2 a,h3 a'))continue;
        let url;
        try{
          url=new URL(a.href);
          if(url.hostname===location.hostname){
            const redirect=url.searchParams.get('uddg')||(url.pathname==='/url'&&url.searchParams.get('q'));
            if(redirect)url=new URL(redirect);
            else if(!(url.pathname==='/goto'&&url.searchParams.has('url')||url.pathname==='/go/v1'&&url.hash))continue;
          }
        }catch{continue}
        if(url.protocol!=='https:'||url.username||url.password||out.some(r=>r.Link===url.href))continue;
        const title=(heading||a).innerText.trim().slice(0,200);
        if(!title)continue;
        const block=a.closest('article,.result,.g,.MjjYud,.snippet,.result-content,[data-type=web],.b_algo,[data-snhf]')||a.parentElement?.parentElement;
        const desc=block?.querySelector('[data-result=snippet],.result__snippet,.VwiC3b,.description,.snippet-description,.b_caption p')||block;
        const via=url.hostname===location.hostname;
        const citation=via?(a.innerText.split('\n').map(l=>l.trim()).find(l=>l.startsWith("https://"))||title):url.href;
        out.push({Title:title,Link:url.href,Citation:citation,Summary:(desc?.innerText||'').trim().slice(0,550)});
        if(out.length>=8)break;
      }
      return out;
    })()
    """;
    async Task<List<Hit>> Search(string query,CancellationToken ct,Form owner){
        var selected=engine;
        if(selected.Id=="bing"){
            try{
                var hits=await BingFeed(query,ct);
                if(hits.Count>0)return hits;
            }catch(Exception e)when(!ct.IsCancellationRequested&&e is HttpRequestException or TaskCanceledException or System.Xml.XmlException){}
        }
        ct.ThrowIfCancellationRequested();
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(22));
        using var surface=new Browser{Visible=false,Size=new Size(1100,800),CreationProperties=new(){UserDataFolder=Path.Combine(root,"WebProfile")}};
        owner.Controls.Add(surface);
        try{
            await surface.EnsureCoreWebView2Async().WaitAsync(limit.Token);
            var core=surface.CoreWebView2;
            core.Settings.AreHostObjectsAllowed=false;
            core.Settings.AreDefaultScriptDialogsEnabled=false;
            core.PermissionRequested+=(_,e)=>e.State=CoreWebView2PermissionState.Deny;
            core.NewWindowRequested+=(_,e)=>e.Handled=true;
            core.DownloadStarting+=(_,e)=>e.Cancel=true;
            var loaded=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            core.NavigationStarting+=(_,e)=>{
                if(!ValidUrl(e.Uri)||Origin(e.Uri)!=Origin(selected.Home)){e.Cancel=true;loaded.TrySetResult(false);}
            };
            core.NavigationCompleted+=(_,e)=>loaded.TrySetResult(e.IsSuccess);
            core.Navigate(selected.Url(query));
            if(!await loaded.Task.WaitAsync(limit.Token))return [];
            for(int i=0;i<12;i++){
                await Task.Delay(350,limit.Token);
                var json=await core.ExecuteScriptAsync(ResultScript).WaitAsync(limit.Token);
                var hits=JsonSerializer.Deserialize<List<Hit>>(json)??[];
                if(hits.Count!=0)return hits;
            }
            return [];
        }catch(OperationCanceledException)when(!ct.IsCancellationRequested){return [];}
    }
}
