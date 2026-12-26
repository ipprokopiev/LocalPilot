using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Web.WebView2.Core;

static class CanvasChecks {
    [STAThread] static void Main(string[] args){
        if(args.Length==2){Pilot.CanvasWorker(args[1],args[0]=="--document-write");return;}
        ApplicationConfiguration.Initialize();Pilot.TestCanvas();
    }
}
partial class Pilot {
    internal static void CanvasWorker(string ext,bool write)=>DocumentWorker(ext,write);
    sealed class CanvasModel:HttpMessageHandler {
        public string Sent="";
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken cancel){
            var obj=JsonNode.Parse(await req.Content!.ReadAsStringAsync(cancel))!;
            Sent=obj["messages"]![1]!["content"]!.ToString();
            if(Sent.Contains("WAIT"))await Task.Delay(30000,cancel);
            return new(){Content=new StringContent(JsonSerializer.Serialize(new{message=new{content="{\"replacement\":\"нов текст\"}"},done=true}))};
        }
    }
    internal static void TestCanvas(){
        root=Directory.CreateTempSubdirectory("LP-canvas-").FullName;
        using var form=new Pilot();Exception? error=null;
        static void Check(bool ok,string label){if(!ok)throw new Exception(label);Console.WriteLine("PASS "+label);}
        form.Shown+=async(_,_)=>{
            try{
                await Task.Delay(3000);form.detect.Stop();form.resourceClock.Stop();
                form.ClearChat();form.save.Checked=true;form.Size=new Size(1240,780);
                form.SetAutonomy(Autonomy.Copies);
                using var watchdog=new System.Windows.Forms.Timer{Interval=200};
                watchdog.Tick+=(_,_)=>{foreach(var d in form.OwnedForms.OfType<Sheet>()){Console.WriteLine("dialog "+d.Text+" "+string.Join(" ",d.Controls.Cast<Control>().Select(c=>c.Text)));d.DialogResult=DialogResult.Cancel;}};
                watchdog.Start();
                async Task<string> Js(string js)=>form.canvasBrowser?.CoreWebView2==null?"null":await form.canvasBrowser.ExecuteScriptAsync(js);
                async Task Until(string js,string label){
                    for(int i=0;i<140;i++){await Task.Delay(100);if(await Js(js)=="true"){Check(true,label);return;}}
                    throw new Exception(label+" "+await Js("document.body.innerText.slice(0,600)"));
                }
                form.input.Text="/canvas";await form.Run();
                await Until("!!window.document.querySelector('#editor')&&!!draft","open via chat");
                Check(!form.split.Panel2Collapsed,"side by side");
                await Js("$('title').value='Проба';ed.value='# Заглавие\\nстар текст\\nSECRET';ed.dispatchEvent(new Event('input'));$('look').click()");
                await Until("pane.querySelector('h1')?.textContent==='Заглавие'","Markdown preview");
                await Js("$('edit').click()");
                await Until("$('state').textContent.includes('компютър')","draft saved");
                Check(LoadCanvasDrafts(form.ChatKey).First().Text.Contains("SECRET"),"draft storage");
                Check(File.Exists(form.current)&&form.conversations.ContainsKey(form.ChatKey),"draft linked to saved chat");
                await Js("ed.setSelectionRange(11,21);$('bold').click();$('look').click()");
                await Until("pane.querySelector('strong')?.textContent==='стар текст'","format selected text");
                await Js("$('edit').click();$('undo').click()");
                await Js("$('close').click()");await Task.Delay(300);form.OpenCanvas();
                await Until("ed.value.endsWith('SECRET')","restore closed draft");
                var original=api;var fake=new CanvasModel();using var client=new HttpClient(fake){BaseAddress=new Uri(HomeOllama)};
                var real=Environment.GetEnvironmentVariable("LP_TEST_MODEL");
                if(real!=null){
                    form.model.SelectedItem=real;
                    using var timeout=new CancellationTokenSource(180000);
                    var answer=await form.CanvasRewrite("тест","Върни само думата ТЕСТ с главни букви.",".md",timeout.Token);
                    Console.WriteLine("Ollama result: "+answer);Check(answer.Trim()=="ТЕСТ","real Ollama selection");
                }
                api=client;form.profiles=[new("Test","unique","2B",["completion"])];
                form.model.Items.Add("Test");form.model.SelectedItem="Test";
                const string ask="ed.setSelectionRange(11,21);box.value='Преработи';$('ask').click()";
                await Js(ask);await Until("mode==='review'","AI suggestion shown");
                Check(JsonNode.Parse(fake.Sent)!["fragment"]!.ToString()=="стар текст"&&fake.Sent.Contains("стар текст")&&!fake.Sent.Contains("SECRET"),"only selection sent");
                await Js("$('reject').click()");Check(await Js("ed.value.includes('стар текст')")=="true","reject keeps original");
                await Js(ask);await Until("mode==='review'","proposal repeated");
                await Js("$('apply').click()");Check(await Js("ed.value==='# Заглавие\\nнов текст\\nSECRET'")=="true","only selected text replaced");
                await Js("$('undo').click()");Check(await Js("ed.value.includes('стар текст')")=="true","undo");
                await Js("$('redo').click()");Check(await Js("ed.value.includes('нов текст')")=="true","redo");
                await Js("box.value='WAIT';$('ask').click()");await Task.Delay(350);await Js("$('ask').click()");
                await Until("!busy&&!offer&&ed.value.includes('нов текст')","cancel without mutation");
                api=original;
                await Js("$('save').click()");await Until("!busy&&$('status').innerText.includes('Запазено')","save copy");
                var path=form.history.Last().Document!;
                Check(File.ReadAllText(path).Contains("нов текст"),"saved bytes");
                await Js("ed.value+='!';ed.dispatchEvent(new Event('input'));$('save').click()");
                await Until("!busy&&$('status').innerText.includes('Запазено')","save revision");
                Check(FileVersions(form.history.Last().Document!).Count==2&&!File.ReadAllText(path).EndsWith("!"),"linked immutable versions");
                foreach(var ext in new[]{".docx",".pdf"}){
                    await Js("start('save',{target:'"+ext+"'})");
                    await Until("!busy&&$('status').innerText.includes('Запазено')","export "+ext);
                    var export=form.history.Last().Document!;
                    Check(Path.GetExtension(export)==ext&&(await ExtractDocument(export,default)).Parts.Any(p=>p.Text.Contains("нов текст")),"reopen "+ext);
                }
                await Js("fmt.value='.html';fmt.dispatchEvent(new Event('change'));ed.value='<h1>Test</h1><script>parent.document.title=123</script>';ed.dispatchEvent(new Event('input'));$('look').click()");
                await Task.Delay(450);
                Check(await Js("!!pane.querySelector('iframe[sandbox]')&&document.title!=='123'")=="true","sandboxed HTML");
                await Js("$('edit').click();fmt.value='.json';fmt.dispatchEvent(new Event('change'));$('save').click()");
                await Until("!busy&&$('status').textContent.includes('JSON')","invalid JSON stopped");
                form.Say("LocalPilot","Пример с код\n\x60\x60\x60python\nprint(42)\n\x60\x60\x60");
                await Task.Delay(350);
                Check(await form.chat.ExecuteScriptAsync("!!document.querySelector('.snippet .toCanvas')")=="true","code button");
                await form.chat.ExecuteScriptAsync("document.querySelector('.snippet .toCanvas').click()");
                await Task.Delay(350);await Until("ed.value.includes('print(42)')&&fmt.value==='.py'","chat code to Canvas");
                form.SetAutonomy(Autonomy.Observe);await Js("$('save').click()");
                await Until("!busy&&$('status').textContent.includes('Наблюдение')","observation blocks save");
                Check(await Js("document.documentElement.scrollWidth<=innerWidth")=="true","no horizontal overflow");
                await using var shot=File.Create(Path.Combine(AppContext.BaseDirectory,"canvas.png"));
                await form.canvasBrowser!.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,shot);
            }catch(Exception e){error=e;}finally{form.Close();}
        };
        Application.Run(form);if(error!=null)throw error;
    }
}
