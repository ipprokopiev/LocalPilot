using System.Text.Json;

static class ChatBuildChecks {
    [STAThread] static void Main()=>Pilot.CheckBuildCards();
}
partial class Pilot {
    internal static void CheckBuildCards(){
        ApplicationConfiguration.Initialize();
        root=Directory.CreateTempSubdirectory("LocalPilot-test-").FullName;
        using var form=new Pilot();
        Exception? error=null;
        form.Shown+=async(_,_)=>{
            try{
                for(int i=0;i<100&&!form.ready;i++)await Task.Delay(150);
                if(!form.ready)throw new Exception("WebView unavailable");
                void Press(Keys key,string text,bool handled=true){
                    var e=new KeyEventArgs(key);
                    typeof(Control).GetMethod("OnKeyDown",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!
                        .Invoke(form.input,[e]);
                    if(form.input.Text!=text||e.SuppressKeyPress!=handled)throw new Exception("History "+key+" "+form.input.Text);
                }
                form.ClearChat();form.Say("ТИ","първо");form.Say("LocalPilot","отговор");
                const string multi="ред 1\r\nред 2";
                form.Say("ТИ",multi);form.Say("LocalPilot","втори отговор");
                form.input.Text="чернова";form.input.Select(3,0);
                Press(Keys.Up,multi);Press(Keys.Up,"първо");Press(Keys.Up,"първо");
                Press(Keys.Down,multi);Press(Keys.Down,"чернова");
                if(form.input.SelectionStart!=3)throw new Exception("caret");
                Press(Keys.Shift|Keys.Up,"чернова",false);
                form.input.Text=multi;form.input.Select(multi.Length,0);Press(Keys.Up,multi,false);
                form.ClearChat();Press(Keys.Up,"",false);
                Console.WriteLine("PASS recall, draft, caret, multiline and chat isolation");
                string Make(string name){
                    var dir=Directory.CreateDirectory(Path.Combine(root,name)).FullName;
                    File.WriteAllText(Path.Combine(dir,"Program.cs"),"class Demo {}");
                    File.WriteAllText(Path.Combine(dir,"MyApp.csproj"),SingleProject);
                    var path=Path.Combine(dir,"MyApp.exe");
                    File.Copy(Path.Combine(AppContext.BaseDirectory,"Marker.exe"),path);
                    return path;
                }
                var a=Make("First build");var b=Make("Second build");
                string Reply(string file)=>"**Компилирах MyApp.exe**\n"+file+"\n\nПрегледай кода.";
                form.save.Checked=true;
                form.SaveReply("A",Reply(a),a);
                form.SaveReply("B",Reply(b),b);
                form.Say("LocalPilot",Reply(b));
                async Task Check(){
                    await Task.Delay(500);
                    var js=form.chat.CoreWebView2;
                    var labels=await js.ExecuteScriptAsync("Array.from(document.querySelectorAll('.build-actions button'),x=>x.textContent).join('|')");
                    if(JsonSerializer.Deserialize<string>(labels)!="Покажи в папката|Стартирай|Покажи в папката|Стартирай")throw new Exception(labels);
                    Console.WriteLine("PASS two action pairs, no action for plain text");
                }
                await Check();
                var legacy=new Turn("assistant",Reply(a),new Snapshot([],"Готово",""));
                if(TurnExe(legacy)!=a||TurnExe(new Turn("assistant",Reply(b)))!=null)throw new Exception("legacy");
                var items=JsonSerializer.Deserialize<List<Turn>>(File.ReadAllText(form.current!))!;
                var old=form.buildActions.Keys.First();
                form.ResetFeed();
                foreach(var item in items)form.Replay(item);
                await Check();
                Press(Keys.Up,"B");Press(Keys.Up,"A");Press(Keys.Down,"B");Press(Keys.Down,"");
                Console.WriteLine("PASS recall after history reload");
                if(form.buildActions.ContainsKey(old))throw new Exception("stale handle");
                Console.WriteLine("PASS restored history with fresh action IDs");
                var command=BuildCommand(b,false);
                if(Path.GetFileName(command.FileName)!="explorer.exe"||!command.ArgumentList.SequenceEqual(["/select,",b]))throw new Exception("folder");
                Console.WriteLine("PASS Explorer selection for second EXE");
                var core=form.chat.CoreWebView2;
                await core.ExecuteScriptAsync("document.querySelector('.build-actions button:last-child').click()");
                bool Ran(string path)=>File.Exists(Path.Combine(Path.GetDirectoryName(path)!,"ran.txt"));
                for(int i=0;i<40&&!Ran(a);i++)await Task.Delay(100);
                if(!Ran(a)||Ran(b))throw new Exception("wrong version");
                Console.WriteLine("PASS launches first EXE with correct working directory");
                File.Delete(b);
                try{BuildCommand(b,true);throw new Exception("missing EXE");}catch(IOException){Console.WriteLine("PASS missing file");}
            }catch(Exception e){error=e;}
            finally{form.Close();}
        };
        Application.Run(form);
        if(error!=null)throw error;
    }
}
