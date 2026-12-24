using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Globalization;
using System.Text.RegularExpressions;

partial class Pilot {
    enum CheckKind { Window, Calculator, Counter }
    static CheckKind TestKind(string goal)=>Regex.IsMatch(goal,@"(?i)калкулатор|calculator")?CheckKind.Calculator:
        Regex.IsMatch(goal,@"(?i)брояч|counter")&&Regex.IsMatch(goal,@"(?i)бутон|click|button|натиск")?CheckKind.Counter:CheckKind.Window;
    sealed record TestResult(bool Passed,string Summary,string Log,string Failure,int FailCount,StartupFailure? Startup=null);
    static string StageName(CheckKind kind)=>kind switch{
        CheckKind.Calculator=>"калкулатор · операции и дисплей",
        CheckKind.Counter=>"брояч · 25 натискания",
        _=>"тестове според задачата"};
    static Fault[] RuntimeFaults(string code,TestResult result){
        var lines=LinesOf(code);
        var failure=result.Failure.ReplaceLineEndings(" ");
        var hint=failure.StartsWith("Layout:")?@"(?i)\.location|\.bounds|\.size|\.clientsize|\.width|\.height|\.left|\.top|\.dock|\.setbounds|controls\.add|new (button|textbox|label)":failure.Contains("бутон")||failure.Contains("дисплей")?@"(?i)button|controls\.add|size =|\.text\s*=|tablelayout|\.dock":
            failure.Contains("/0=")?@"(?i)case .{0,2}/|divide|==\s*0|zero|нула|error|греш| / ":
            failure.Contains("Натискане")||failure.Contains("Брояч")?@"(?i)\.click|\.text\s*=|\+\+|\.exit|\.close|if\s*\(":
            @"(?i)case |\.click|\.text\s*=|switch|parse\(|compute\(|result\s*=|=>";
        if(result.Startup!=null){
            hint=@"(?i)Application\.Run\s*\(|\bMain\s*\(|\.Close\s*\(|Application\.Exit|\bOnLoad\s*\(|\.Load\s*\+=";
        }
        var hits=Enumerable.Range(0,lines.Length).Where(i=>Regex.IsMatch(lines[i],hint)).ToList();
        string action=failure.Split(' ')[0];
        if(action.Length>1&&action[0]=='C'){
            char op=action.FirstOrDefault(c=>"+-*/".Contains(c));
            if(op!=0)hits=hits.OrderByDescending(i=>lines[i].Contains("\""+op+"\"")||lines[i].Contains("'"+op+"'")||lines[i].Contains(" "+op+" ")).ToList();
        }
        if(hits.Count==0)hits.Add(Math.Max(0,Array.FindIndex(lines,l=>l.Contains("Application.Run"))));
        return hits.Take(4).Select(i=>new Fault(i+1,"LP200: UI test failed: "+failure[..Math.Min(failure.Length,200)])).ToArray();
    }
    static partial class WindowTests {
        delegate bool Visit(nint hwnd,nint param);
        [DllImport("user32.dll")] static extern bool EnumChildWindows(nint hwnd,Visit visit,nint param);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint hwnd,out uint pid);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(nint hwnd);
        [DllImport("user32.dll")] static extern bool IsWindowEnabled(nint hwnd);
        [DllImport("user32.dll")] static extern bool GetWindowRect(nint hwnd,out RECT rect);
        [DllImport("user32.dll")] static extern nint GetParent(nint hwnd);
        [DllImport("user32.dll")] static extern bool ScreenToClient(nint hwnd,ref Point point);
        [DllImport("user32.dll")] static extern nint ChildWindowFromPointEx(nint hwnd,Point point,uint flags);
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left,Top,Right,Bottom; }
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(nint hwnd,StringBuilder name,int size);
        [DllImport("user32.dll",EntryPoint="SendMessageTimeoutW")] static extern nint Send(nint hwnd,uint msg,nint wp,nint lp,uint flags,uint ms,out nint value);
        [DllImport("user32.dll",EntryPoint="SendMessageTimeoutW",CharSet=CharSet.Unicode)] static extern nint Read(nint hwnd,uint msg,nint wp,StringBuilder lp,uint flags,uint ms,out nint value);
        static string ClassOf(nint hwnd){var b=new StringBuilder(160);GetClassName(hwnd,b,b.Capacity);return b.ToString().ToUpperInvariant();}
        static string Caption(nint hwnd){
            var b=new StringBuilder(300);
            if(Read(hwnd,13,b.Capacity,b,2,900,out _)==0)throw new IOException("Контролата не отговаря.");
            return b.ToString().Trim().Replace('−','-');
        }
        static string Key(nint b)=>Caption(b).Replace("&","").ToUpperInvariant() switch {
            "×" or "X" or "✕"=>"*","÷"=>"/",","=>".","AC" or "С" or "ИЗЧИСТИ" or "CLEAR"=>"C",var text=>text};
        static bool IsNumber(string value,decimal n)=>decimal.TryParse(value.Replace(',','.'),NumberStyles.AllowDecimalPoint|NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out var actual)&&actual==n;
        [DllImport("user32.dll",EntryPoint="GetWindowLongW")] static extern int Style(nint hwnd,int index);
        [DllImport("user32.dll",EntryPoint="SendMessageTimeoutW",CharSet=CharSet.Unicode)] static extern nint SetText(nint hwnd,uint msg,nint wp,string value,uint flags,uint ms,out nint result);
        static async Task<TestResult> RunCase(string exe,string goal,CancellationToken cancel,TestSession session,string key,int index=-1,bool restarted=false){
            var kind=CheckKind.Window;
            var report=new StringBuilder();
            int passed=0,failed=0;
            string first="",step="Старт";
            void Assert(bool ok,string detail){
                session.Live?.Invoke(new(detail,null,ok));
                report.AppendLine((ok?"OK   ":"FAIL ")+detail);
                if(ok)passed++;else{failed++;if(first=="")first=detail;}
            }
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(TimeSpan.FromSeconds(session.Live==null?24:60));var ct=timeout.Token;
            ct.ThrowIfCancellationRequested();
            var clock=Stopwatch.StartNew();
            Diagnostics.Launched(LaunchState.Starting,0);
            Process Launch(){
                try{return Process.Start(new ProcessStartInfo(exe){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(exe)!})??throw new IOException("Неуспешен старт.");}
                catch(Exception e){Diagnostics.Launched(LaunchState.LaunchError,clock.ElapsedMilliseconds);Diagnostics.Error("test.start",e);throw;}
            }
            session.Live?.Invoke(new(restarted?"Стартирам отново":index<0?"Стартирам "+key:"Проверка "+(index+1)));
            using var child=Launch();
            var phase=LaunchState.WaitingForWindow;
            StartupFailure? startup=null;
            bool Own(nint handle)=>!child.HasExited&&GetWindowThreadProcessId(handle,out uint id)!=0&&id==child.Id;
            nint window=0;
            void Respond(){
                ct.ThrowIfCancellationRequested();
                if(!Own(window)||!IsWindowVisible(window)||!IsWindowEnabled(window)||Send(window,0,0,0,2,1000,out _)==0)
                    throw new IOException("Прозорецът е затворен или не отговаря.");
            }
            async Task Click(nint handle){
                Respond();
                if(!Own(handle)||!IsWindowVisible(handle)||!IsWindowEnabled(handle)||!GetWindowRect(handle,out var r)||!GetWindowRect(window,out var main)||
                   r.Right<=main.Left||r.Left>=main.Right||r.Bottom<=main.Top||r.Top>=main.Bottom||r.Right<=r.Left||r.Bottom<=r.Top)
                    throw new IOException("Бутонът е недостъпен.");
                var middle=new Point((r.Left+r.Right)/2,(r.Top+r.Bottom)/2);
                var parent=GetParent(handle);
                if(!Own(parent)||!ScreenToClient(parent,ref middle)||ChildWindowFromPointEx(parent,middle,1)!=handle)
                    throw new IOException("Бутонът е закрит или извън видимата област.");
                var caption=session.Live!=null?Caption(handle):"";
                if(Send(handle,0xF5,0,0,2,1400,out _)==0)throw new IOException("Няма отговор на натискането.");
                await Task.Delay(45,ct);Respond();
                await ShowStep(session,window,Own,"Натискам „"+caption+"“",ct);
            }
            try{
                for(int i=0;i<80;i++){
                    await Task.Delay(110,ct);child.Refresh();
                    if(child.HasExited)throw new IOException("Приложението се затвори при стартиране.");
                    window=child.MainWindowHandle;if(window!=0)break;
                }
                if(window==0){phase=LaunchState.NoWindow;throw new IOException("Липсва главен прозорец.");}
                phase=LaunchState.Settling;
                await Task.Delay(450,ct);
                if(ClassOf(window)=="#32770"){phase=LaunchState.Dialog;throw new IOException("Вместо главен прозорец се появи диалог.");}
                phase=LaunchState.NotResponding;
                Respond();phase=LaunchState.Ready;
                var buttons=new List<nint>();var screens=new List<nint>();
                EnumChildWindows(window,(h,_)=>{
                    if(!Own(h)||!IsWindowVisible(h))return true;
                    string cls=ClassOf(h);
                    if(cls.Contains("BUTTON"))buttons.Add(h);
                    else if(cls.Contains("EDIT")||cls.Contains("STATIC"))screens.Add(h);
                    return true;
                },0);
                Diagnostics.Launched(phase,clock.ElapsedMilliseconds,null,buttons.Count,screens.Count);
                await ShowStep(session,window,Own,restarted?"След рестартиране":"Прозорецът е готов",ct);
                if(index<0){
                    if(session.Visual!=null){
                        session.Visual.Frame=Capture(window,buttons.Concat(screens).Where(Own).ToArray(),Own);
                        if(session.Visual.Frame.Error!="")return new(false,"Дефект в интерфейса",session.Visual.Frame.Error,session.Visual.Frame.Error,1);
                    }
                    // Retain the existing regression suites only when the required UI is present.
                    if(TestKind(goal)==CheckKind.Calculator&&"0123456789+-*/=C".All(c=>buttons.Any(b=>Key(b)==c.ToString())))kind=CheckKind.Calculator;
                    if(TestKind(goal)==CheckKind.Counter&&buttons.Count==1&&(Key(buttons[0])=="0"||screens.Count==1&&Key(buttons[0]) is "+" or "+1"))kind=CheckKind.Counter;
                    // For a specific request, generate tests for that behavior instead of substituting a generic suite.
                    if(Regex.IsMatch(goal,@"(?i)провери|при натискане|трябва|очаквам|\bverify\b|\bshould\b|\bexpect\b|→"))kind=CheckKind.Window;
                    if(BasicCalculator(goal)&&!Regex.IsMatch(goal,@"(?i)научен|програмист|scientific")){
                        var required=Regex.IsMatch(goal,@"(?i)десетич|decimal")?"0123456789+-*/=C.":"0123456789+-*/=C";
                        var missing=required.Where(c=>buttons.Count(b=>Key(b)==c.ToString())!=1).ToArray();
                        if(missing.Length>0||screens.Count==0){
                            var problem=missing.Length>0?"Липсващи или дублирани бутони: "+new string(missing):"Липсва дисплей.";
                            return new(false,"Непълен интерфейс","FAIL "+problem,problem,Math.Max(12,missing.Length+12));
                        }
                    }
                    kind=session.Strategy(key,kind);
                }
                if(kind==CheckKind.Window){
                    var widgets=new List<Widget>();
                    GetWindowRect(window,out var main);
                    foreach(var h in buttons.Concat(screens)){
                        if(!Own(h)||!GetWindowRect(h,out var box)||box.Top>=main.Bottom||box.Left>=main.Right)continue;
                        var style=Style(h,-16);
                        bool edit=ClassOf(h).Contains("EDIT");
                        if(edit&&(style&32)!=0)continue;
                        string role=buttons.Contains(h)?"button":edit&&(style&2048)==0?"input":"output";
                        widgets.Add(new(0,h,role,Clip(Caption(h),100),box.Left-main.Left,box.Top-main.Top));
                    }
                    if(Regex.IsMatch(goal,@"(?i)меню|menu")){
                        int ordinal=0;
                        foreach(var caption in await MenuItems(window,child.Id,null,ct))
                            widgets.Add(new(0,window,"menu",caption,++ordinal,int.MaxValue));
                    }
                    widgets=widgets.OrderBy(w=>w.Y).ThenBy(w=>w.X).Select((w,i)=>w with{Id=i+1}).ToList();
                    if(index<0){
                        Respond();
                        if(!child.HasExited)child.Kill(true);
                        await child.WaitForExitAsync(cancel);
                        session.Live?.Invoke(new("Подготвям проверки според задачата…"));
                        var proposed=await session.ForWindow(key,goal,widgets,cancel);
                        int failures=0;
                        for(int i=0;i<proposed.cases.Length;i++){
                            var one=await FreshCase(exe,goal,cancel,session,key,i);
                            report.AppendLine(one.Log);
                            if(!one.Passed){failures++;if(first=="")first=one.Failure;}
                        }
                        return new(failures==0,$"{key} · {proposed.cases.Length-failures}/{proposed.cases.Length} успешни проверки",report.ToString(),first,failures);
                    }
                    var test=(await session.ForWindow(key,goal,widgets,ct)).cases[index];
                    var actions=new List<string>();
                    if(restarted)actions.Add("След рестартиране");
                    foreach(var s in restarted?Array.Empty<ActionStep>():test.steps){
                        Respond();
                        step="Проверка "+(index+1)+" · "+s.action;
                        if(s.action=="wait"){
                            session.Live?.Invoke(new("Изчаквам "+s.value+" ms"));
                            await Task.Delay(int.Parse(s.value),ct);
                            Respond();await ShowStep(session,window,Own,"Проверявам след изчакване",ct);continue;
                        }
                        if(s.action=="restart"&&session.Generated){
                            await ShowStep(session,window,Own,"Затварям за проверка на запазените данни",ct);
                            if(!Own(window)||Send(window,16,0,0,2,2000,out _)==0)throw new IOException("Неуспешно затваряне.");
                            await child.WaitForExitAsync(ct).WaitAsync(TimeSpan.FromSeconds(4),ct);
                            if(child.ExitCode!=0)throw new IOException("Грешка при затваряне.");
                            return await RunCase(exe,goal,cancel,session,key,index,true);
                        }
                        if(s.action=="file"&&session.Generated){
                            await ShowStep(session,window,Own,"Проверявам "+s.value,ct);
                            var text=await SavedText(exe,s.value,ct);
                            Assert(Matches(text,test.match,test.expected),"Файл "+s.value+" → "+text.Length+" знака · очаквам "+Quote(test.expected));
                            break;
                        }
                        var w=widgets.Single(x=>x.Id==s.id);
                        if(!Own(w.Handle)||!IsWindowVisible(w.Handle)||!IsWindowEnabled(w.Handle))throw new NoCoverage("Контролата вече не е достъпна.");
                        if(s.action=="menu"){
                            var names=await MenuItems(window,child.Id,w.Label,ct);
                            var contents=string.Join(", ",names);
                            await ShowStep(session,window,Own,"Отварям меню „"+w.Label+"“",ct);
                            Assert(names.Any(n=>Matches(n,test.match,test.expected)),"Меню "+w.Label+" → "+Clip(contents)+" · очаквам "+Quote(test.expected));
                            break;
                        }
                        if(s.action=="click"){
                            if(Caption(w.Handle)!=w.Label)throw new NoCoverage("Текстът на бутона се промени. Нужен е нов план.");
                            actions.Add("Натисни "+Quote(w.Label));await Click(w.Handle);
                        }else{
                            if(!ClassOf(w.Handle).Contains("EDIT")||(Style(w.Handle,-16)&(2048|32))!=0)throw new NoCoverage("Полето е защитено.");
                            actions.Add("Въведи "+Quote(s.value));
                            if(SetText(w.Handle,12,0,s.value,2,900,out var success)==0||success==0)throw new NoCoverage("Полето не прие тестовия вход.");
                            await Task.Delay(60,ct);
                            await ShowStep(session,window,Own,"Въвеждам "+Quote(s.value),ct);
                        }
                    }
                    if(test.target!=0){
                    var target=widgets.Single(w=>w.Id==test.target);
                    string actual="";
                    for(int i=0;i<12;i++){
                        await Task.Delay(100,ct);Respond();
                        if(!Own(target.Handle)||!IsWindowVisible(target.Handle)||ClassOf(target.Handle).Contains("EDIT")&&(Style(target.Handle,-16)&32)!=0)throw new NoCoverage("Резултатът не се вижда или е защитен.");
                        actual=Caption(target.Handle);
                        if(Matches(actual,test.match,test.expected))break;
                    }
                    await ShowStep(session,window,Own,"Проверявам резултата",ct);
                    Assert(Matches(actual,test.match,test.expected),string.Join(", ",actions)+" → "+Quote(actual)+" · очаквам "+Explain(test.match)+" "+Quote(test.expected));
                }
                }else if(kind==CheckKind.Counter){
                    step="Брояч";
                    var b=buttons.Single();
                    var output=Key(b)=="0"?b:screens.Single();
                    for(int i=1;i<=25;i++){
                        step="Натискане "+i;
                        await Click(b);var value=Caption(output);
                        Assert(IsNumber(value,i),step+" → "+value+" (очаквам "+i+")");
                        if(failed>0)break;
                    }
                }else{
                    step="Бутони";
                    var keys=buttons.GroupBy(Key).Where(g=>g.Count()==1).ToDictionary(g=>g.Key,g=>g.Single());
                    foreach(char k in "0123456789+-*/=C")if(!keys.ContainsKey(k.ToString()))throw new IOException("Липсва еднозначен бутон "+k+". Видими бутони: "+string.Join(" ",keys.Keys));
                    if(screens.Count==0)throw new IOException("Не откривам стандартен дисплей.");
                    GetWindowRect(window,out var rect);
                    var display=screens.OrderByDescending(h=>IsNumber(Caption(h),0)).ThenByDescending(h=>ClassOf(h).Contains("EDIT")).ThenByDescending(h=>{GetWindowRect(h,out var r);return r.Bottom-r.Top;}).First();
                    async Task Enter(string actions){
                        foreach(char k in actions){
                            if(!keys.TryGetValue(k.ToString(),out var button))throw new IOException("Липсва бутон "+k);
                            await Click(button);
                        }
                    }
                    async Task Case(string actions,decimal expected){
                        step=actions;await Enter(actions);var actual=Caption(display);
                        Assert(IsNumber(actual,expected),actions+" → "+actual+" (очаквам "+expected.ToString(CultureInfo.InvariantCulture)+")");
                    }
                    await Case("C2+3=",5);
                    await Case("C9-4=",5);
                    await Case("C3-8=",-5);
                    await Case("C6*7=",42);
                    await Case("C8/2=",4);
                    await Case("C1/4=",0.25m);
                    await Case("C12+34=",46);
                    await Case("C78C2+1=",3);
                    if(keys.ContainsKey(".")||Regex.IsMatch(goal,@"(?i)десетич|decimal"))await Case("C1.5+2=",3.5m);
                    step="C8/0=";await Enter(step);var zero=Caption(display);
                    Assert(Regex.IsMatch(zero,@"(?i)греш|error|нула|zero|недопуст|невалид|невъзмож|не може|не се дел|undefined|неопредел"),step+" → "+zero+" (очаквам съобщение за грешка)");
                    await Case("C7+2=",9);
                }
            }catch(NoCoverage){throw;}
            catch(TimeoutException){Assert(false,step+" • приложението не отговори.");}
            catch(OperationCanceledException)when(!cancel.IsCancellationRequested){Assert(false,step+" • изтече времето за теста.");}
            catch(Exception e)when(!cancel.IsCancellationRequested){
                if(phase!=LaunchState.Ready){
                    int? exit=child.HasExited?child.ExitCode:null;
                    startup=new(exit.HasValue?LaunchState.EarlyExit:phase,exit);
                    Diagnostics.Launched(startup.Reason,clock.ElapsedMilliseconds,exit);
                    Assert(false,step+" • "+startup.Description);
                }else{Diagnostics.Error("test.exception",e);Assert(false,step+" • "+e.Message);}
            }
            finally{
                if(!child.HasExited){try{child.Kill(true);}catch(InvalidOperationException){}}
                await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            }
            cancel.ThrowIfCancellationRequested();
            var summary=StageName(kind)+" · "+passed+"/"+(passed+failed)+" успешни проверки";
            return new(failed==0&&passed>0,summary,report.ToString(),first,failed,startup);
        }
    }
}
