using Microsoft.Web.WebView2.Core;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;

static class WebChecks {
    [STAThread] static void Main(string[] args){
        if(args.Length==2&&args[0]=="--document-read"){Pilot.ReadTestDocument(args[1]);return;}
        ApplicationConfiguration.Initialize();
        Pilot.TestWeb();
    }
}
partial class Pilot {
    internal static void ReadTestDocument(string ext)=>DocumentWorker(ext);
    static void CheckWeb(bool ok,string label){
        if(!ok)throw new Exception(label);
        Console.WriteLine("PASS "+label);
    }
    sealed class WebTestHandler:HttpMessageHandler {
        public Queue<string> Steps=new();
        public bool Image;
        public string Context="";
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct){
            if(req.Method==HttpMethod.Get){
                if(req.RequestUri!.AbsolutePath.EndsWith("bad.pdf"))return new(HttpStatusCode.Redirect);
                return new(HttpStatusCode.OK){Content=new StringContent("test document 2026")};
            }
            var body=JsonNode.Parse(await req.Content!.ReadAsStringAsync(ct))!;
            var user=body["messages"]![1]!;
            Context=user["content"]!.ToString();
            Image=user["images"]?[0]?.ToString().Length>1000;
            var content=body["format"]!=null?Steps.Dequeue():"Проверени оферти 10.50";
            return new(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(new{message=new{content},done=true}))};
        }
    }
    internal static void TestWeb(){
        root=Directory.CreateTempSubdirectory("LP-browser-").FullName;
        bool real=Environment.GetEnvironmentVariable("LP_REAL_WEB")=="1";
        using var f=new Pilot();
        Exception? error=null;
        f.Shown+=async(_,_)=>{
            try{
                using var deadline=new CancellationTokenSource(160000);
                var ct=deadline.Token;
                f.status.TextChanged+=(_,_)=>Console.WriteLine(f.status.Text);
                var handler=new WebTestHandler();
                var testApi=new HttpClient(handler){BaseAddress=new Uri("https://mock.test/")};
                f.OpenBrowser();
                while(f.view?.CoreWebView2==null)await Task.Delay(100,ct);
                await Task.Delay(1100,ct);
                var core=f.view.CoreWebView2;
                void Fixture(CoreWebView2 c){
                    c.AddWebResourceRequestedFilter("https://*.test/*",CoreWebView2WebResourceContext.Document);
                    c.WebResourceRequested+=(_,a)=>{
                        var uri=new Uri(a.Request.Uri);
                        string body=uri.AbsolutePath=="/"?
                        "<title>Store</title><main>Това е каталог на магазина. Вижте подробности за продуктите. <a href='/offer'>Бял PLA филамент</a><a href='/checkout'>Плати</a></main>":
                        "<title>PLA</title><main><h1>White PLA filament 500 g</h1><p class=price><del>42 €</del>10.50 €</p><p>Доставка 3 € · В наличност</p><input placeholder='Град'><input type=password><select aria-label='Цвят'><option>Black</option><option value='w'>White</option></select><input type=file><a href='/checkout'>Плати</a></main>";
                        a.Response=c.Environment.CreateWebResourceResponse(new MemoryStream(System.Text.Encoding.UTF8.GetBytes("<meta charset=utf-8>"+body)),200,"OK","Content-Type: text/html; charset=utf-8");
                    };
                }
                Fixture(core);
                f.Grant(["https://one.test","https://two.test"],5);
                var name="qwen3.5:4b";
                if(!real)api=testApi;
                using var tick=new System.Windows.Forms.Timer{Interval=120};
                bool accept=true;
                tick.Tick+=(_,_)=>{
                    foreach(var dialog in f.OwnedForms){
                        if(deadline.IsCancellationRequested||!accept){dialog.Close();continue;}
                        if(f.view?.Source?.Host is "one.test" or "two.test"){
                            var btn=dialog.Controls.OfType<Button>().FirstOrDefault(b=>b.Text is "Попълни" or "Сравни" or "Анализирай" or "Прикачи");
                            if(btn!=null)btn.PerformClick();else dialog.Close();
                        }
                    }
                };
                tick.Start();
                await f.DriveWeb("/web отвори one.test",name,ct);
                f.live=null;
                handler.Steps=new(["{\"action\":\"link\",\"id\":2}","{\"action\":\"link\",\"id\":1}","{\"action\":\"finish\",\"id\":0}"]);
                await f.DriveWeb("/web намери каква е цената на белия PLA филамент в този каталог",name,ct);
                Console.WriteLine(f.history.Last().content);
                CheckWeb(core.Source=="https://one.test/offer"&&f.history.Last().content.Replace(',','.').Contains("10.50"),"adaptive navigation and evidence");
                CheckWeb(f.ReadRoutes().Count==1&&!File.ReadAllText(f.WebMemoryFile).Contains("one.test"),"per-site route memory");
                CheckWeb(!f.history.Last().content.Contains("42")&&f.history.Last().content.Contains("21.00 €/kg"),"old price excluded from direct reply");
                var evidence=await WebEvidence(core,ct);
                CheckWeb(!evidence.Text.Contains("42"),"old price excluded from model context");
                if(real){
                    var answer=await f.SummarizeWeb("Обобщи с едно изречение актуалната цена на опаковката и доставката.",name,[evidence],ct);
                    Console.WriteLine(answer);
                    var reply=answer.Split("**Данни от страниците**")[0];
                    CheckWeb(!reply.Contains("42")&&reply.Replace(',','.').Contains("10.5"),"Ollama answer without stale price");
                    return;
                }
                await f.DriveWeb("/web отвори one.test",name,ct);
                await f.DriveWeb("/web намери описанието на продукта",name,ct);
                CheckWeb(handler.Steps.Count==0&&core.Source=="https://one.test/offer","invalid suggestion, replan and successful retry");
                CheckWeb(f.history.Last().content.Contains("Доставка 3 €"),"verifiable delivery evidence");
                f.live=null;
                CheckWeb((await f.Elements(core,ct)).Count(x=>x.Role=="field")==2,"password excluded");
                await f.DriveWeb("/web попълни Варна в поле Град и попълни White в поле Цвят",name,ct);
                CheckWeb(await core.ExecuteScriptAsync("document.querySelector('input').value==='Варна'&&document.querySelector('select').value==='w'")=="true","form and variant");
                accept=false;
                CheckWeb(!await f.SelectWeb(core,new("fill","Град\nДруг"),ct)&&await core.ExecuteScriptAsync("document.querySelector('input').value==='Варна'")=="true","denied edit");
                accept=true;
                var file=await core.ExecuteScriptAsync("!!("+UploadField+")");
                CheckWeb(file=="true","upload field");
                var fixtureFile=Path.Combine(root,"fixture.txt");
                File.WriteAllText(fixtureFile,"test");
                await f.UploadDocument(core,site=>site=="https://one.test"?fixtureFile:null,ct);
                CheckWeb(await core.ExecuteScriptAsync("document.querySelector('input[type=file]').files[0].name==='fixture.txt'")=="true","selected fixture attached inside local browser");
                await core.ExecuteScriptAsync("document.querySelector('input[type=file]').value=''");
                await core.ExecuteScriptAsync("document.body.appendChild(document.querySelector('input[type=file]').cloneNode())");
                CheckWeb(await core.ExecuteScriptAsync("!!("+UploadField+")")=="false","ambiguous upload blocked");
                var second=await f.NewWebTab(ct);
                Fixture(second);second.Navigate("https://two.test/offer");await f.WaitPage(ct);
                await f.DriveWeb("/web сравни разделите",name,ct);
                CheckWeb(!handler.Context.Contains("42")&&handler.Context.Contains("one.test")&&handler.Context.Contains("two.test")&&handler.Context.Contains("Доставка")&&handler.Context.Contains("21.00 €/kg")&&handler.Context.Contains("Black, White"),"cross-store comparison");
                await f.DriveWeb("/web превключи на раздел 1",name,ct);
                CheckWeb(f.view?.CoreWebView2==core&&await core.ExecuteScriptAsync("document.querySelector('input').value==='Варна'")=="true","tab state");
                f.RemoveWebTab(f.webTabs[1]);
                f.profiles=[new(name,"","4B",["vision","completion"])];
                if(!f.model.Items.Contains(name))f.model.Items.Add(name);
                f.model.SelectedItem=name;
                await f.DriveWeb("/web виж екрана",name,ct);
                CheckWeb(handler.Image,"WebView2 image sent to test vision provider");
                var guard=new RouteGuard();
                CheckWeb(guard.Accept("a","link","test")&&!guard.Accept("a#x","link","test")&&SensitiveWebAction("https://one.test/checkout"),"repeat and checkout guards");
                using var bytes=new MemoryStream();
                await FetchDocument(testApi,new Uri("https://one.test/file.txt"),bytes,ct);
                string temp=Path.Combine(root,"file.txt");File.WriteAllBytes(temp,bytes.ToArray());
                CheckWeb((await ExtractDocument(temp,ct)).Parts.First().Text.Contains("2026"),"download and worker extraction");
                foreach(var path in new[]{"bad.pdf","unsafe.exe"}){
                    bool blocked=false;
                    try{await FetchDocument(testApi,new Uri("https://one.test/"+path),bytes,ct);}catch{blocked=true;}
                    CheckWeb(blocked,"blocked "+path);
                }
            }catch(Exception e){Console.WriteLine(e);error=e;}finally{f.Close();}
        };
        Application.Run(f);
        if(error!=null)throw error;
    }
}
