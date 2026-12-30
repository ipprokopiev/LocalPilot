using System.Text.Json.Nodes;
using System.Net;
static class ModelManagerChecks {
    [STAThread] static void Main(){
        ApplicationConfiguration.Initialize();
        Pilot.TestManager();
    }
}
partial class Pilot {
    sealed class ModelMock:HttpMessageHandler {
        public bool installed;
        public int pulls;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct){
            var route=req.RequestUri!.AbsolutePath;
            string payload=req.Content==null?"":await req.Content.ReadAsStringAsync(ct);
            string id=payload==""?"":JsonNode.Parse(payload)!["model"]!.ToString();
            HttpResponseMessage Reply(string text)=>new(HttpStatusCode.OK){Content=new StringContent(text)};
            if(route=="/api/tags")return Reply(installed?"""{"models":[{"name":"smollm2:135m","size":271000000,"digest":"test","details":{"parameter_size":"135M"}}]}""":"""{"models":[]}""");
            if(route=="/api/show")return Reply("""{"capabilities":["completion"]}""");
            if(route=="/api/pull"){
                if(id=="bad:latest")return Reply("""{"error":"file does not exist"}""");
                if(id=="stalled:latest")await Task.Delay(5000,ct);
                if(id!="smollm2:135m")throw new Exception(id);
                pulls++;await Task.Delay(200,ct);installed=true;
                return Reply("{\"total\":100,\"completed\":64}\n{\"status\":\"success\"}\n");
            }
            if(route=="/api/delete"&&req.Method==HttpMethod.Delete&&id=="smollm2:135m"){installed=false;return Reply("");}
            return new HttpResponseMessage(HttpStatusCode.BadRequest);
        }
    }
    internal static void TestManager(){
        static void Check(bool ok,string label){
            if(!ok)throw new Exception(label);
            Console.WriteLine("PASS "+label);
        }
        static IEnumerable<Control> All(Control c)=>c.Controls.Cast<Control>().SelectMany(k=>All(k).Prepend(k));
        root=Directory.CreateTempSubdirectory("LP-manager-").FullName;
        var liveApi=api;
        var mock=new ModelMock();
        api=new HttpClient(mock){BaseAddress=new Uri("http://127.0.0.1:11434/")};
        using var form=new Pilot();Exception? failure=null;
        form.Shown+=async(_,_)=>{
            try{
                await Task.Delay(2200);
                form.detect.Stop();form.resourceClock.Stop();form.model.SelectedItem=AutoId;
                Check(form.settingsKey.Visible&&form.settingsKey.Bottom<form.strip.ClientSize.Height,"settings visible in sidebar");
                Check(offers.All(x=>LibraryId(x.Id)==x.Id)&&LibraryId("a.io/z")==null&&LibraryId("qwen:cloud")==null&&LibraryId("x & calc")==null,"local tags");
                try{await TransferModel("bad:latest",false,(_,_)=>{},default);throw new Exception("accepted error");}catch(InvalidDataException){Check(true,"server error");}
                int percent=0;
                await TransferModel("smollm2:135m",false,(_,p)=>percent=p,default);
                Check(percent==64,"streamed download progress");
                mock.installed=false;mock.pulls=0;
                using(var ct=new CancellationTokenSource(100)){
                    try{await TransferModel("stalled:latest",false,(_,_)=>{},ct.Token);throw new Exception("not cancelled");}
                    catch(OperationCanceledException){Check(true,"stop");}
                }
                using var start=new System.Windows.Forms.Timer{Interval=180};
                start.Tick+=async(_,_)=>{
                    if(form.OwnedForms.FirstOrDefault(x=>x.Text=="Модели и задачи") is not Form d)return;
                    start.Stop();
                    try{
                        Button BtnWith(string key)=>All(d).OfType<Button>().First(b=>b.Visible&&(b.Text==key||b.AccessibleName==key));
                        void Capture(string name){using var image=new Bitmap(d.Width,d.Height);d.DrawToBitmap(image,d.ClientRectangle);image.Save(Path.Combine(AppContext.BaseDirectory,name+".png"));}
                        BtnWith("＋ Каталог").PerformClick();Capture("catalog");
                        var field=All(d).OfType<TextBox>().Single(x=>x.Visible);
                        field.Text="smollm2";
                        BtnWith("Инсталирай smollm2:135m").PerformClick();await Task.Delay(650);
                        Check(form.profiles.Single().Text&&form.model.Items.Contains("smollm2:135m"),"one click + classification");
                        d.Controls.OfType<Button>().Single(b=>b.Text.StartsWith("Инсталирани")).PerformClick();
                        BtnWith("Избери smollm2:135m").PerformClick();
                        Check(form.model.SelectedItem as string=="smollm2:135m","use for chat");
                        Capture("installed");
                        BtnWith("Обнови smollm2:135m").PerformClick();await Task.Delay(650);
                        Check(mock.pulls==2,"update");
                        form.SaveRoles(new(){[Job.Chat]="smollm2:135m"},false);
                        foreach(bool yes in new[]{false,true}){
                            using var confirm=new System.Windows.Forms.Timer{Interval=120};
                            confirm.Tick+=(_,_)=>{if(d.OwnedForms.FirstOrDefault() is Form child){confirm.Stop();child.DialogResult=yes?DialogResult.OK:DialogResult.Cancel;}};
                            confirm.Start();BtnWith("Премахни smollm2:135m").PerformClick();await Task.Delay(400);
                            Check(mock.installed!=yes,yes?"delete":"decline delete");
                        }
                        Check(form.InAuto&&form.profiles.Count==0&&form.assignments[Job.Chat]=="auto","fallback and saved roles");
                    }catch(Exception e){failure=e;}finally{d.Close();}
                };
                start.Start();form.settingsKey.PerformClick();Check(!start.Enabled,"opened from sidebar");
                if(failure==null&&Environment.GetEnvironmentVariable("LP_TEST_INVENTORY")=="1"){
                    api=liveApi;
                    var lan=Environment.GetEnvironmentVariable("LP_TEST_INVENTORY_LAN");
                    if(!string.IsNullOrEmpty(lan)){
                        var address=OllamaAddress(lan);
                        await form.ActivateServer(address,[address.AbsoluteUri]);
                    }
                    await form.RefreshProfiles(false,true);
                    Check(form.profiles.Count>0,"read live Ollama inventory "+form.profiles.Count);
                    using var capture=new System.Windows.Forms.Timer{Interval=350};
                    capture.Tick+=async(_,_)=>{
                        if(form.OwnedForms.FirstOrDefault(x=>x.Text=="Модели и задачи") is not Form d)return;
                        capture.Stop();
                        try{
                            Button Filter(string label)=>All(d).OfType<Button>().First(b=>b.Text.StartsWith(label+" · "));
                            if(!string.IsNullOrEmpty(lan)){
                                for(int i=0;i<80&&Filter("Локални").Text.EndsWith("· 0");i++)await Task.Delay(100);
                                var count=await ProbeServer(new Uri(HomeOllama),default);
                                Check(count>0&&Filter("Локални").Text=="Локални · "+count&&Filter("LAN").Text=="LAN · "+form.profiles.Count,"both sources");
                                Check(Filter("Инсталирани").Text=="Инсталирани · "+(count+form.profiles.Count),"total count");
                                Filter("Локални").PerformClick();
                                Check(!All(d).OfType<Label>().Any(l=>l.Text.StartsWith("LAN  ·")),"local filter");
                                Filter("LAN").PerformClick();
                                Check(!All(d).OfType<Label>().Any(l=>l.Text.StartsWith("Този компютър  ·"))&&api.BaseAddress==OllamaAddress(lan),"LAN filter without switching");
                                Filter("Всички").PerformClick();
                            }
                            using var shot=new Bitmap(d.Width,d.Height);
                            d.DrawToBitmap(shot,d.ClientRectangle);shot.Save(Path.Combine(AppContext.BaseDirectory,"live.png"));
                            Check(form.profiles.All(p=>All(d).OfType<Label>().Any(l=>l.Visible&&l.Text==p.Id)),"real model cards");
                            if(!string.IsNullOrEmpty(lan)){
                                var before=form.profiles.Count;
                                var pick=All(d).OfType<Button>().First(b=>b.Text=="Избери"&&b.AccessibleName?.EndsWith(" · 127.0.0.1:11434")==true);
                                var expected=pick.AccessibleName!.Split(" · ")[0]["Избери ".Length..];
                                using var confirm=new System.Windows.Forms.Timer{Interval=120};
                                confirm.Tick+=(_,_)=>{if(d.OwnedForms.FirstOrDefault() is Form child){confirm.Stop();child.DialogResult=DialogResult.OK;}};
                                confirm.Start();pick.PerformClick();
                                for(int i=0;i<120&&(form.model.SelectedItem as string!=expected||Filter("LAN").Text!="LAN · "+before);i++)await Task.Delay(100);
                                Check(api.BaseAddress==new Uri(HomeOllama)&&form.model.SelectedItem as string==expected,"select on other endpoint");
                                Check(Filter("LAN").Text=="LAN · "+before,"retained LAN inventory after switch");
                            }
                        }catch(Exception e){failure=e;}finally{d.Close();}
                    };
                    capture.Start();form.settingsKey.PerformClick();Check(!capture.Enabled,"opened with live inventory");
                }
            }catch(Exception e){failure=e;}finally{form.Close();}
        };
        Application.Run(form);if(failure!=null)throw new Exception("Model manager",failure);
    }
}
