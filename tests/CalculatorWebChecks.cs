using Microsoft.Web.WebView2.WinForms;
using Microsoft.Web.WebView2.Core;
using System.Text.Json;
using System.Text.RegularExpressions;
class CalculatorWebChecks{
    [STAThread] static void Main(string[] args){
        ApplicationConfiguration.Initialize();
        Pilot.TestCalculatorPage(args[0],args[1]);
    }
}
partial class Pilot{
    public static void TestCalculatorPage(string output,string transcript){
        var config=TestConfigPath();
        root=Directory.CreateTempSubdirectory("LP-CalcWeb-").FullName;
        File.Copy(config,ModelFile);
        var target=TestWorker(Access());
        using var lan=TeamHttp(target.Address);
        api=lan;
        var trace=new TraceBuffer();
        var input=File.ReadAllText(transcript);
        var question=Regex.Match(input,@"(?m)^/exe .+$").Value;
        var translated=Regex.Match(input,@"(?s)Default UI language: Bulgarian\.\s*(.*?)\s*Advisory design only").Groups[1].Value;
        if(translated.Length<20)throw new Exception("Missing translation");
        trace.Line(question+"\nTranslateGemma • "+translated);
        using var view=new RequestView(trace.Read,"Калкулатор · HTML · "+target.Label());
        using var timer=new System.Windows.Forms.Timer{Interval=500};
        string path=Path.Combine(output,"Model-run.txt");
        timer.Tick+=(_,_)=>File.WriteAllText(path,trace.Read());
        view.Shown+=async(_,_)=>{
            jobTrace.Value=trace;
            timer.Start();
            using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(8));
            var ct=timeout.Token;
            try{
                await ValidateWorker(target,ct);
                string feedback="";
                for(int i=1;i<=(Environment.GetEnvironmentVariable("LP_TEST_REPLAY")!=null?1:3);i++){
                    trace.Line("Опит "+i);
                    var raw=new System.Text.StringBuilder();
                    if(i==1&&Environment.GetEnvironmentVariable("LP_TEST_REPLAY") is {Length:>0} saved){
                        var page=Regex.Match(File.ReadAllText(saved),@"(?is)<!doctype html>.*?</html>");
                        if(page.Success){raw.Append(page.Value);trace.Line("Проверка на записания отговор на модела");trace.Add(page.Value);}
                    }
                    if(raw.Length==0)await TeamRequest(target,"Return ONLY one complete standalone offline HTML file including CSS and JavaScript. No dependencies, imports, network, storage, external resources or markdown. Compact app under 60 lines. Generate ALL keypad buttons dynamically from one string containing all digits 0123456789 and .+-*/=C using one loop and one click handler. Use one read-only input for the display. Support multi-digit operands and decimal point. Compute the displayed arithmetic expression on equals, handle invalid or non-finite results by displaying Error. Clear resets the display. Avoid long CSS or explanations. Never use user-supplied code. No dialogs.",translated+feedback,ct,codeStream:s=>raw.Append(s));
                    var answer=Regex.Replace(raw.ToString().Trim(),@"(?i)^\x60{3}(?:html)?\s*|\s*\x60{3}$","");
                    var html=Regex.Replace(answer.Trim(),@"(?i)^html\s*(?=<)","").Trim();
                    if(!html.StartsWith("<")||Regex.IsMatch(html,@"(?i)https?:|file:|<iframe|<object|fetch\(|XMLHttpRequest|document\.cookie|localStorage|<embed|window\.open")){feedback="\nOnly self-contained HTML. No remote URLs.";continue;}
                    File.WriteAllText(Path.Combine(output,$"attempt-{i}.txt"),html);
                    string? fail=await CheckPage(html,output,ct);
                    if(fail==null){
                        File.WriteAllText(Path.Combine(output,"Calculator.html"),html);
                        trace.Line("PASS · Calculator.html");Environment.ExitCode=0;return;
                    }
                    trace.Line("FAIL "+fail);
                    if(fail.Contains("Infinity")||fail.Contains("NaN")||fail.StartsWith("C1.5+2.5=")){
                        bool fraction=fail.StartsWith("C1.5+2.5=");
                        var handler=Regex.Match(html,fraction?@"(?im)^[ \t]*function\s+appendDecimal\s*\(\s*\)\s*\{.*?\r?\n(?= *function | *</script>)":@"(?im)^[ \t]*function\s+(?:calculate|calculateResult|evaluate|compute)\s*\(\s*\)\s*\{.*?\r?\n(?= *function | *</script>)",RegexOptions.Singleline);
                        if(handler.Success){
                            string previous="";
                            for(int attempt=0;attempt<4;attempt++){
                            var replacement=new System.Text.StringBuilder();
                            trace.Line("Проверка и поправка от модела · "+handler.Value.Split('\n')[0]);
                            await TeamRequest(target,fraction?"Return ONLY the complete corrected JavaScript function, same name and inputs, no markdown. Bug: checking the entire currentInput string for a dot is wrong. The digits of the last operand occur after the last space. Validate only the final operand, including when there are no spaces (first number). Support a single operand as well as many. Split the string on spaces and check the last part. Example: pressing decimal after '1.5 + 2' must produce '1.5 + 2.' but pressing it again must have no effect. Preserve the rest of the input and refresh display. No explanation.":"Return ONLY the complete corrected JavaScript function, same name and inputs. No markdown or explanation. Preserve working calculations and existing variables. JavaScript division by zero does not throw an exception. Validate the numeric result with Number.isFinite before displaying it. For non-finite results display Error instead.",(fraction?"Use existing global variables currentInput and display. Do NOT declare them again, do NOT access document, do NOT use getElementById. Write only function appendDecimal() with no arguments. Use split on currentInput and pop to get final number. Test that number for a dot. Append to currentInput if allowed and assign display.value. Existing code for context only:\n"+html.Split("<script>")[1].Split("function appendDecimal")[0]+"":fail+"\n"+handler.Value)+previous,ct,codeStream:s=>replacement.Append(s));
                            var fenced=Regex.Match(replacement.ToString(),@"(?is)\x60{3}(?:javascript|js)?\s*(.*?)\x60{3}");
                            var proposed=Regex.Replace((fenced.Success?fenced.Groups[1].Value:replacement.ToString()).Trim(),@"(?i)^\x60{3}(?:javascript|js)?\s*|\s*\x60{3}$","");
                            if(proposed.StartsWith("function ")&&proposed.EndsWith("}")&&!Regex.IsMatch(proposed,@"(?i)</?script|fetch\(|XMLHttpRequest|document\.cookie|localStorage|window\.open")){
                                var patched=html.Remove(handler.Index,handler.Length).Insert(handler.Index,proposed+"\n");
                                var issue=await CheckPage(patched,output,ct);
                                if(issue==null){
                                    File.WriteAllText(Path.Combine(output,"Calculator.html"),patched);
                                    trace.Line("PASS · Calculator.html");Environment.ExitCode=0;return;
                                }
                                trace.Line("FAIL "+issue);
                                previous="\nThis attempt failed: "+proposed+"\n"+issue+". Fix that regression too.";
                            }
                            }
                        }
                    }
                    feedback="\nPrevious attempt failed this check: "+fail+". Start fresh. Return a complete working HTML file.";
                }
                throw new Exception("No passing page");
            }catch(Exception e){trace.Line(e.Message);Environment.ExitCode=1;}
            finally{timer.Stop();File.WriteAllText(path,trace.Read());view.Close();}
        };
        Application.Run(view);
    }
    static async Task<string?> CheckPage(string html,string output,CancellationToken ct){
        using var test=new Form{Text="LocalPilot · Проверка",ClientSize=new Size(500,640)};
        var web=new WebView2{Dock=DockStyle.Fill};
        test.Controls.Add(web);test.Show();
        var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(root,"view"));
        await web.EnsureCoreWebView2Async(env);
        var core=web.CoreWebView2;
        core.Settings.IsWebMessageEnabled=false;
        core.Settings.AreHostObjectsAllowed=false;
        core.Settings.AreDefaultScriptDialogsEnabled=false;
        core.NewWindowRequested+=(_,e)=>e.Handled=true;
        core.DownloadStarting+=(_,e)=>e.Cancel=true;
        core.PermissionRequested+=(_,e)=>e.State=CoreWebView2PermissionState.Deny;
        core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
        core.WebResourceRequested+=(_,e)=>e.Response=env.CreateWebResourceResponse(null,403,"Blocked","");
        var done=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        core.NavigationCompleted+=(_,e)=>done.TrySetResult(e.IsSuccess);
        core.NavigateToString(html);
        await done.Task.WaitAsync(TimeSpan.FromSeconds(10),ct);
        await Task.Delay(350,ct);
        using(var screenshot=File.Create(Path.Combine(output,"Screen.png")))await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,screenshot);
        foreach(var (keys,expected) in new[]{("C2+3=","5"),("C12+34=","46"),("C3-8=","-5"),("C6*7=","42"),("C8/2=","4"),("C1/4=","0.25"),("C1.5+2=","3.5"),("C8/0=","Error"),("C9-4=","5"),("C1.5+2.5=","4"),("C1..5+2=","3.5")}){
            string script="""
            (()=>{for(const key of 'KEYS'){
            const b=[...document.querySelectorAll('button')].find(x=>x.offsetWidth&&x.innerText.trim().replace('×','*').replace('÷','/').replace('−','-').replace('AC','C')===key);
            if(!b)return 'Missing '+key;b.click()}
            return document.querySelector('input')?.value??'missing display'})()
            """.Replace("KEYS",keys);
            string result=JsonSerializer.Deserialize<string>(await core.ExecuteScriptAsync(script))??"";
            string line=keys+" → "+result+" (expected "+expected+")";
            jobTrace.Value?.Line(line);
            if(result.Trim()!=expected&&!(expected=="Error"&&Regex.IsMatch(result,"(?i)error|греш|zero|нула")))return line;
        }
        return null;
    }
}
