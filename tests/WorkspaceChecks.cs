static class WorkspaceChecks{
    [STAThread] static void Main(){
        ApplicationConfiguration.Initialize();Pilot.TestWorkspace();
    }
}
partial class Pilot{
    internal static void TestWorkspace(){
        void Check(bool ok,string text){
            if(!ok)throw new Exception(text);
            Console.WriteLine("PASS "+text);
        }
        Check(RequestRouter.Decide("/kbfind тест",false,false)==new RequestRoute(EntryPoint.Lookup,"тест"),"direct lookup");
        Check(RequestRouter.Decide("/график проверка",false,false).Target==EntryPoint.Schedule,"schedule");
        Check(RequestRouter.Decide("/skill brief test",false,false).Target==EntryPoint.Prompt,"skill content");
        Check(RequestRouter.Decide("/kb hello",true,false).Target==EntryPoint.Stop,"stop precedence");
        Check(RequestRouter.Decide("/kb hello",false,true).Target==EntryPoint.Core,"resume precedence");
        Check(RequestRouter.Decide("/mcp demo ? test",false,false)==new RequestRoute(EntryPoint.Mcp,"demo ? test"),"MCP command");
        Check(RequestRouter.Decide("/mcp demo",false,true).Target==EntryPoint.Core,"no MCP on resume");
        int calls=0;
        var engine=new ConversationEngine((_,tools,_,_)=>{
            Check(!tools,"search cannot use tools");
            return Task.FromResult("Отговор");
        },(_,_,_)=>throw new Exception("unexpected action"));
        var request=new ConversationRequest("Въпрос",null,"Публичен източник","Проект",true,[("user","личен текст")]);
        Check(ConversationEngine.Compose(request).Count==2,"no project or history in search context");
        Check(engine.Respond(request,_=>{},_=>{},_=>{},default).Result.Answer!.EndsWith("Публичен източник"),"sources preserved");
        engine=new ConversationEngine((_,_,_,_)=>Task.FromResult("""{"action":"read","file":"one.txt","answer":"Проверка"}"""),
            (_,_,_)=>{calls++;return null;});
        Check(engine.Respond(request with{Sources=null},_=>{},_=>{},_=>{},default).Result.Answer==null&&calls==1,"declined action stops");
        root=Directory.CreateTempSubdirectory("LP-Workspace-").FullName;
        var file=Path.Combine(root,"legacy.json");
        File.WriteAllText(file,"""[{"role":"user","content":"Здравей"}]""");
        Check(ReadChat(file).Single().content=="Здравей","legacy history");
        LocalStore.Write(file,new[]{new Turn("assistant","Отговор")});
        Check(ReadChat(file).Single().content=="Отговор"&&Directory.GetFiles(root,"*.tmp").Length==0,"atomic local storage");
        using var form=new Pilot();Exception? error=null;
        void Snap(Form window,string name){
            using var image=new Bitmap(window.Width,window.Height);
            window.DrawToBitmap(image,new Rectangle(0,0,image.Width,image.Height));
            image.Save(Path.Combine(AppContext.BaseDirectory,name+".png"));
        }
        form.Shown+=async(_,_)=>{
            try{
                await Task.Delay(2100);
                form.detect.Stop();form.resourceClock.Stop();
                Snap(form,"workspace");
                Check(form.agent.Bottom<=form.strip.Height,"visible sidebar controls");
                Check(form.commands.Find("excel").Single().Title=="Създай Excel","command search");
                form.input.Text="Чернова";
                form.InvokeAction("Създай .exe");
                Check(form.input.Text=="/exe Чернова"&&form.active==null,"preserve draft and wait for Enter");
                form.input.Clear();
                using var timer=new System.Windows.Forms.Timer{Interval=300};
                timer.Tick+=(_,_)=>{
                    if(form.OwnedForms.FirstOrDefault(x=>x.Text=="Инструменти") is not Form d)return;
                    timer.Stop();Snap(d,"commands");d.Close();
                };
                timer.Start();form.WorkspaceKey(Keys.Control|Keys.K);
                Check(!timer.Enabled,"command palette");
                form.Size=form.MinimumSize;await Task.Delay(180);Snap(form,"compact");
                Console.WriteLine($"form {form.ClientSize} split {form.split.Bounds} panel {form.split.Panel1.Bounds} main {form.input.Parent!.Parent!.Bounds} send {form.send.PointToScreen(Point.Empty)}");
                Check(form.split.Right<=form.ClientSize.Width&&form.split.Panel1.Width<=form.split.Width&&form.input.Parent!.Parent!.Width<=form.split.Width,"compact fit");
                Check(form.agent.Bottom<=form.strip.Height,"small window sidebar");
                form.ToggleSidebar();Check(!form.strip.Visible,"collapsed");
                form.OpenBrowser();await Task.Delay(1300);
                Check(form.browserForm!=null&&!form.split.Panel2Collapsed,"real side browser");
                form.split.SplitterDistance=390;await Task.Delay(160);
                Snap(form,"split");
                Check(form.picker.Right<form.reload.Left,"model controls");
                form.Side(false);Check(!form.strip.Visible,"sidebar state after browser");
                form.ToggleSidebar();
                Check(form.split.Panel1.Width==form.split.Width,"compact fit after browser");
                int before=form.input.Parent!.Height;
                form.input.Text="Първи ред\r\nВтори ред\r\nТрети ред\r\nПоследен";
                Check(form.input.Parent.Height>before,"multiline grows");
                form.input.Clear();Check(form.input.Parent.Height==before,"composer contracts");
                if(!form.ready)throw new Exception("webview not ready");
                form.Say("ТИ","Как да работя с моите файлове?");
                form.Say("LocalPilot","Отвори **База знания** и добави папка с документи.");
                await Task.Delay(450);
                Check(await form.chat.CoreWebView2.ExecuteScriptAsync("[...document.querySelectorAll('.reply-tools button')].filter(b=>b.textContent==='Копирай отговора').length")=="1","copy answer without user text");
                Check(await form.chat.CoreWebView2.ExecuteScriptAsync("document.querySelectorAll('.reply-tools .toCanvas').length")=="1","Canvas action on reply only");
                using var stream=File.Create(Path.Combine(AppContext.BaseDirectory,"feed.png"));
                await form.chat.CoreWebView2.CapturePreviewAsync(Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png,stream);
                Check(stream.Length>1000,"chat rendered");
            }catch(Exception e){error=e;}finally{form.Close();}
        };
        Application.Run(form);if(error!=null)throw error;
    }
}
