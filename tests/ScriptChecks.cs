using System.Text.Json;
using System.Text.Json.Nodes;
static class ScriptChecks {
    [STAThread] static void Main(){
        ApplicationConfiguration.Initialize();
        Pilot.ScriptChecksRun();
    }
}
partial class Pilot {
    const string ScriptTask="/script JavaScript удвои входното число";
    sealed class ScriptReplies:HttpMessageHandler {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct){
            var prompt=JsonNode.Parse(await req.Content!.ReadAsStringAsync(ct))!["messages"]![0]!["content"]!.ToString();
            var reply=prompt.StartsWith("Split")?JsonSerializer.Serialize(new{items=new[]{ScriptTask}}):
                prompt.StartsWith("Write a complete")?"const n = Number(require('fs').readFileSync(0,'utf8'));\nconsole.log(n+2);":
                prompt.StartsWith("Design")?"""{"cases":[{"input":"6","match":"number","expected":"12"},{"input":"-2","match":"number","expected":"-4"}]}""":
                prompt.StartsWith("Edit existing")?"""{"edits":[{"source":"2 |console.log(n+2);","replacement":"console.log(n*2);"}]}""":
                """{"items":[true]}""";
            return new(){Content=new StringContent(JsonSerializer.Serialize(new{message=new{content=reply},done=true})+"\n")};
        }
    }
    internal static void ScriptChecksRun(){
        if(ScriptChoice("напиши Python скрипт за число")?.File!="main.py"||ScriptChoice("/exe конзолно приложение")!=null)throw new Exception("route");
        root=Directory.CreateTempSubdirectory("LP-node-").FullName;
        using var f=new Pilot();
        Exception? error=null;
        f.Shown+=async(_,_)=>{
            try{
                await Task.Delay(3500);
                f.resourceClock.Stop();f.detect.Stop();
                api=new HttpClient(new ScriptReplies()){BaseAddress=api.BaseAddress};
                using var clock=new System.Windows.Forms.Timer{Interval=120};
                int approved=0;
                clock.Tick+=(_,_)=>{
                    foreach(var dialog in f.OwnedForms){
                        var b=dialog.Controls.OfType<Button>().FirstOrDefault(x=>x.Text is "Тествай" or "Изпълни");
                        if(b!=null){approved++;b.PerformClick();break;}
                    }
                };
                clock.Start();
                f.model.SelectedIndex=f.model.Items.Count-1;
                f.save.Checked=false;
                using var limit=new CancellationTokenSource(60000);
                await f.CreateScript(ScriptTask,"mock",ScriptChoice(ScriptTask)!,limit.Token,root);
                Console.WriteLine(f.history.Last().content);
                if(approved!=2||!File.Exists(Path.Combine(f.dir,"MyAppSetup.exe"))||
                    !File.ReadAllText(Path.Combine(f.dir,"main.js")).Contains("n*2")||!f.history.Last().content.Contains("2/2"))throw new Exception("script delivery");
                Console.WriteLine("PASS Node.js first failure, precise edit, repeat tests, installer and documentation");
            }catch(Exception e){error=e;}finally{f.Close();}
        };
        Application.Run(f);
        if(error!=null)throw new Exception("Script checks",error);
    }
}
