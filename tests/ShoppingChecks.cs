using Microsoft.Web.WebView2.Core;
using System.Text.Json;
using System.Text.Json.Nodes;

static class ShoppingChecks {
    [STAThread] static void Main(){
        ApplicationConfiguration.Initialize();
        Pilot.TestShopping();
    }
}
partial class Pilot {
    internal static void TestShopping(){
        const string example="/web влез в shop.test и добави  5 броя в количката най-евтиния бял PLA филамент";
        if(!CartRequest(example)||CartRequest("не добавяй в количката")||!CartRequest("Добави 1 бр. чай в кошницата")||
            UnitPrice("12,50 €")!=(12.50m,"EUR")||UnitPrice("£1,099.00")!=(1099m,"GBP")||UnitPrice("1-5 €")!=null)throw new Exception("Parser");
        root=Directory.CreateTempSubdirectory("LP-shop-").FullName;
        using var f=new Pilot();
        Exception? error=null;
        f.Shown+=async(_,_)=>{
            try{
                using var timeout=new CancellationTokenSource(90000);
                var ct=timeout.Token;
                f.OpenBrowser();
                while(f.view?.CoreWebView2==null)await Task.Delay(100,ct);
                var core=f.view.CoreWebView2;
                await Task.Delay(600,ct);
                core.NavigationStarting+=(_,a)=>Console.WriteLine("GET "+a.Uri);
                if(Environment.GetEnvironmentVariable("LP_TEST_STORE")=="1"){
                    async Task Visit(string url){
                        if(Origin(url)!="https://izot.bg")throw new Exception("Origin");
                        core.Navigate(url);await f.WaitPage(ct);
                    }
                    async Task<JsonObject> Inspect(object args){
                        var raw=await core.ExecuteScriptAsync(shopCode+"("+JsonSerializer.Serialize(args)+")");
                        Console.WriteLine(raw[..Math.Min(raw.Length,750)]);
                        var result=JsonNode.Parse(raw)!.AsObject();
                        if(result["error"]!=null)throw new Exception(result["error"]!.ToString());
                        return result;
                    }
                    await Visit("https://izot.bg/");
                    Console.WriteLine(await f.CompareOffers("бял PLA филамент",5,Inspect,Visit));
                    return;
                }
                string dir=Directory.CreateDirectory(Path.Combine(root,"fixture")).FullName;
                void Page(string name,string html)=>File.WriteAllText(Path.Combine(dir,name+".html"),"<meta charset=utf-8>"+html);
                string Card(string id,string name,string price)=>$"<article class=product><h3><a href='{id}.html'>{name}</a></h3><span class=price>{price} €</span></article>";
                Page("index","<a href='?add-to-cart=42'>PLA филаменти</a><a href='pla.html'>PLA филаменти</a>");
                Page("pla","<a href='white.html'>Бял</a>");
                Page("white",Card("wrong","Black PLA filament","1")+Card("wrong","White PETG filament","2")+Card("high","Бял PLA филамент","15")+"<a rel=next href='two.html'>2</a>");
                Page("two",Card("low","White PLA filament","5")+Card("good","White PLA filament A","<del>20 €</del>10,50"));
                foreach(var id in new[]{"low","good"}){
                    Page(id,$"<a href='cart.html'>Количка</a><h1>White PLA filament{(id=="good"?" A":"")}</h1><div class=summary><span class=price>10.50 €</span><form class=cart onsubmit='localStorage.qty=Number(localStorage.qty||1)+Number(this.quantity.value);return false'><input type=number name=quantity value=1 max={(id=="good"?8:2)}><button>Добавяне в количката</button></form></div>");
                }
                Page("cart","<div class=cart-item><a href='good.html'>White PLA filament A</a><input class=qty value=1></div><script>document.querySelector('input').value=localStorage.qty||1</script>");
                core.AddWebResourceRequestedFilter("https://shop.test/*",CoreWebView2WebResourceContext.Document);
                core.WebResourceRequested+=(_,a)=>{
                    var name=new Uri(a.Request.Uri).AbsolutePath.Trim('/');
                    if(name=="")name="index.html";
                    if(name!=Path.GetFileName(name)||!File.Exists(Path.Combine(dir,name)))throw new Exception(name);
                    a.Response=core.Environment.CreateWebResourceResponse(new MemoryStream(File.ReadAllBytes(Path.Combine(dir,name))),200,"OK","Content-Type: text/html; charset=utf-8");
                };
                f.Grant(["https://shop.test"],5);
                using var clock=new System.Windows.Forms.Timer{Interval=150};
                int prompts=0;bool approve=true;
                clock.Tick+=(_,_)=>{
                    foreach(var dialog in f.OwnedForms){
                        if(core.Source=="https://shop.test/good.html"&&dialog.Controls.OfType<Button>().FirstOrDefault(btn=>btn.Text=="Добави 5 бр.") is Button b){prompts++;if(approve)b.PerformClick();else dialog.Close();}
                        else if(timeout.IsCancellationRequested)dialog.Close();
                    }
                };
                clock.Start();
                await f.DriveWeb(example,"test",ct);
                Console.WriteLine(f.history.Last());
                if(prompts!=1||await core.ExecuteScriptAsync("Number(localStorage.qty)")!="6"||f.live?.Final?.Caption!="Готово")throw new Exception("Cart mismatch");
                approve=false;
                await f.DriveWeb("/web отвори shop.test и добави 5 бр. от най-евтиния бял PLA филамент в кошницата","test",ct);
                if(prompts!=1||await core.ExecuteScriptAsync("Number(localStorage.qty)")!="6"||!f.history.Last().content.Contains("лимит"))throw new Exception("Existing quantity not included");
                await core.ExecuteScriptAsync("localStorage.qty=1");
                await f.DriveWeb(example,"test",ct);
                if(prompts!=2||await core.ExecuteScriptAsync("Number(localStorage.qty)")!="1"||!f.history.Last().content.Contains("Отказано"))throw new Exception("Cancel failed");
                Console.WriteLine("Shopping OK");
            }catch(Exception e){Console.WriteLine(e);error=e;}finally{f.Close();}
        };
        Application.Run(f);
        if(error!=null)throw error;
    }
}
