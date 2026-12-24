using Microsoft.Web.WebView2.Core;
using System.Text;
using System.Text.Json;
static class SearchChecks {
    [STAThread] static void Main(){
        ApplicationConfiguration.Initialize();
        Pilot.TestEngines();
    }
}
partial class Pilot {
    internal static void TestEngines(){
        root=Directory.CreateTempSubdirectory("LP-search-").FullName;
        using var form=new Pilot();
        Exception? error=null;
        static void Verify(bool ok,string name){
            if(!ok)throw new Exception(name);
            Console.WriteLine("PASS "+name);
        }
        form.Shown+=async(_,_)=>{
            try{
                using var stop=new CancellationTokenSource(150000);
                var ct=stop.Token;
                Verify(form.engine.Id=="bing","default");
                await Task.Delay(750,ct);
                form.OpenBrowser();
                while(form.view?.CoreWebView2==null)await Task.Delay(100,ct);
                var core=form.view.CoreWebView2;
                await Task.Delay(400,ct);
                if(Environment.GetEnvironmentVariable("LP_TEST_SEARCH")=="1"){
                    foreach(var option in engines){
                        form.UseEngine(option);
                        try{
                            var result=await form.Search("Wikipedia",ct,form);
                            Console.WriteLine(option.Name+" results "+result.Count+" "+(result.Count>0?result[0].Source.Split('\n')[0][..Math.Min(result[0].Source.Split('\n')[0].Length,70)]:""));
                        }catch(Exception e){Console.WriteLine(option.Name+" "+e.Message);}
                    }
                    return;
                }
                void PickEngine(string id,string action){
                    using var timer=new System.Windows.Forms.Timer{Interval=150};
                    timer.Tick+=(_,_)=>{
                        var d=form.OwnedForms.FirstOrDefault(x=>x.Text=="Модели и задачи");
                        if(d==null)return;
                        timer.Stop();
                        try{
                            var controls=d.Controls.OfType<Button>().ToList();
                            controls.Single(b=>b.Text=="Търсачка").PerformClick();
                            var provider=d.Controls.OfType<Panel>().SelectMany(p=>p.Controls.OfType<Button>()).Single(b=>b.Tag is SearchEngine e&&e.Id==id);
                            if(!provider.Visible)throw new Exception("invisible setting");
                            provider.PerformClick();
                            controls.Single(b=>b.Text==action).PerformClick();
                        }catch(Exception ex){error=ex;d.Close();}
                    };
                    timer.Start();form.ShowModels();
                    if(error!=null)throw error;
                }
                PickEngine("google","Откажи");
                Verify(form.engine.Id=="bing","cancel");
                PickEngine("duckduckgo","Запази");
                Verify(form.engine.Id=="duckduckgo","save");
                using(var second=new Pilot())Verify(second.engine==form.engine,"restart");
                core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.Document);
                core.WebResourceRequested+=(_,args)=>{
                    var html="<meta charset=utf-8><article><a href='https://example.test/one'><h3>Example</h3></a><span data-result=snippet>Sample</span></article>";
                    args.Response=core.Environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(html)),200,"OK","Content-Type: text/html");
                };
                using var menu=form.SearchMenu();
                foreach(var option in engines){
                    menu.DropDownItems.OfType<ToolStripMenuItem>().Single(x=>Equals(x.Tag,option)).PerformClick();
                    Verify(form.engine==option&&form.browserForm!.Controls.OfType<Panel>().SelectMany(p=>p.Controls.OfType<Panel>()).SelectMany(p=>p.Controls.OfType<TextBox>()).Any(b=>b.PlaceholderText.EndsWith(option.Name)),"menu and address bar "+option.Name);
                    const string q="бял PLA + & #";
                    await form.DriveWeb("/web потърси в интернет "+q,"mock",ct);
                    Verify(new Uri(core.Source)==new Uri(option.Url(q)),"default route "+option.Name);
                    var hits=JsonSerializer.Deserialize<List<Hit>>(await core.ExecuteScriptAsync(ResultScript));
                    Verify(hits?.Count==1&&hits[0].Summary=="Sample","extract "+option.Name);
                    Verify(WebCommands("търси в "+option.Name+" София").Single().Provider==option,"explicit "+option.Name);
                }
                await form.DriveWeb("/web търси в Google Варна","mock",ct);
                Verify(new Uri(core.Source).Host=="www.google.com"&&form.engine.Id=="brave","one-off override");
            }catch(Exception e){Console.WriteLine(e);error=e;}finally{form.Close();}
        };
        Application.Run(form);if(error!=null)throw error;
    }
}
