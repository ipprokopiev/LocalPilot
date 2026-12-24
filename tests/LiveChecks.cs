using System.Text.Json;
using System.Text.Json.Nodes;

static class LiveChecks {
    [STAThread] static void Main()=>Pilot.LiveChecksMain();
}
partial class Pilot {
    sealed class TestPlanner:HttpMessageHandler {
        public Plan Script=new([]);
        public int Calls;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct){
            var prompt=JsonNode.Parse(await req.Content!.ReadAsStringAsync(ct))!["messages"]![1]!["content"]!.ToString();
            if(++Calls==1)Console.WriteLine(prompt.Split("actual window:").Last());
            return new(){Content=new StringContent(JsonSerializer.Serialize(new{message=new{content=JsonSerializer.Serialize(Script)},done=true})+"\n")};
        }
    }
    static void LiveAssert(bool ok,string text){
        if(!ok)throw new Exception(text);
        Console.WriteLine("PASS "+text);
    }
    internal static void LiveChecksMain(){
        ApplicationConfiguration.Initialize();
        root=Directory.CreateTempSubdirectory("LocalPilot-test-").FullName;
        try{
            using var form=new Form{Size=new(580,710),ShowInTaskbar=false,Text="LocalPilot · тест"};
            var view=new TestView(()=>{},()=>{});
            form.Controls.Add(view);form.Show();
            var suite=Task.Run(()=>CheckWindow(ev=>form.Invoke((Action)(()=>view.UpdateStep(ev)))));
            while(!suite.IsCompleted){Application.DoEvents();Thread.Sleep(10);}
            suite.GetAwaiter().GetResult();
            LiveAssert(view.Controls.OfType<PictureBox>().Single().Image!=null,"render preview in test panel");
        }finally{Directory.Delete(root,true);}
    }
    static async Task CheckWindow(Action<TestEvent> show){
        const string source="""
        using System.Windows.Forms;
        class Demo {
            [STAThread] static void Main(){
                ApplicationConfiguration.Initialize();
                var f=new Form{Text="Notes",ClientSize=new Size(370,190)};
                var m=new MenuStrip();
                var item=new ToolStripMenuItem("File");
                item.DropDownItems.Add("About");
                m.Items.Add(item);f.MainMenuStrip=m;
                var text=new TextBox{Top=50,Left=20,Width=300};
                var b=new Button{Top=100,Left=20,Text="Save",Width=110,Height=35};
                if(File.Exists("note.txt"))text.Text=File.ReadAllText("note.txt");
                b.Click+=(s,e)=>{
                    if(text.Text=="crash")Environment.Exit(7);
                    if(text.Text=="hang")Thread.Sleep(7000);
                    File.WriteAllText("note.txt",text.Text);
                };
                f.Controls.AddRange([m,text,b]);
                Application.Run(f);
            }
        }
        """;
        File.WriteAllText(Path.Combine(root,"Notes.csproj"),SingleProject);
        File.WriteAllText(Path.Combine(root,"Program.cs"),source);
        var build=await Dot(root,default,"publish","-c","Release","-r","win-x64","--self-contained","false","-p:PublishSingleFile=true","-o","out");
        if(build.code!=0)throw new Exception(build.log);
        var exe=Path.Combine(root,"out","Notes.exe");
        if(Environment.GetEnvironmentVariable("LP_TEST_OLLAMA") is string model){
            using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(3));
            var real=new TestSession(model,(_,prompt)=>{Console.WriteLine(prompt);return true;}){
                Generated=true,Live=e=>{Console.WriteLine(e.Text);show(e);}
            };
            var liveResult=await WindowTests.Run(exe,"Провери дали Save записва въведения текст във файл note.txt. Направи два теста с различни кратки думи. За всеки въведи думата в полето, натисни Save и провери текста на файла.",timeout.Token,real,"Notes");
            LiveAssert(liveResult.Passed&&liveResult.Log.Contains("note.txt"),"Ollama "+model+" live planning and file verification");
        }
        var handler=new TestPlanner();
        var original=api;
        using var fake=new HttpClient(handler){BaseAddress=original.BaseAddress};
        api=fake;
        try{
            const string goal="save to note.txt, restart, menu File";
            var events=new List<TestEvent>();
            void Live(TestEvent ev){events.Add(ev);show(ev);Console.WriteLine(ev.Text);}
            TestSession NewSession(bool approve=true)=>new("test",(_,_)=>approve){Generated=true,Live=Live,Visual=new VisualCheck(null,null,(_,_)=>{})};
            Scenario file=new([new("set",1,"alpha"),new("click",2,""),new("file",0,"note.txt")],0,"equals","alpha");
            Scenario restart=new([new("set",1,"beta"),new("click",2,""),new("restart",0,"")],1,"equals","beta");
            Scenario menu=new([new("menu",3,"")],0,"contains","About");
            handler.Script=new([file,restart,menu]);
            var session=NewSession();
            var result=await WindowTests.Run(exe,goal,default,session,"Notes");
            LiveAssert(result.Passed,result.Log);
            LiveAssert(events.Count(e=>e.Image!=null)>5&&events.Last().End&&events.Count(e=>e.Passed==true&&!e.End)==3,"live frames and checks");
            LiveAssert(!File.Exists(Path.Combine(root,"out","note.txt")),"isolated data");
            LiveAssert(!ValidTestFile("../note.txt")&&!ValidTestFile("NUL.txt")&&!ValidTestFile("a.exe"),"reject paths and devices");
            handler.Script=new([restart with{expected="not beta"}]);
            var mismatch=await WindowTests.Run(exe,goal,default,NewSession(),"Notes");
            LiveAssert(!mismatch.Passed&&mismatch.Log.Contains("beta"),"detect incorrect restored value");
            try{await WindowTests.Run(exe,goal,default,NewSession(false),"Notes");throw new Exception("plan ran");}
            catch(NoCoverage){LiveAssert(true,"rejected plan");}
            foreach(var mode in new[]{"crash","hang"}){
                handler.Script=new([file with{steps=[new("set",1,mode),new("click",2,""),new("file",0,"note.txt")]}]);
                var failed=await WindowTests.Run(exe,goal,default,NewSession(),"Notes");
                LiveAssert(!failed.Passed&&failed.Failure.Contains("click"),"detect "+mode);
            }
            using var stop=new CancellationTokenSource();
            var cancelled=NewSession();cancelled.Live=e=>{if(e.Image!=null)stop.Cancel();};
            try{await WindowTests.Run(exe,goal,stop.Token,cancelled,"Notes");throw new Exception("not stopped");}
            catch(OperationCanceledException){LiveAssert(true,"cancel live run");}
        }finally{api=original;}
    }
}
