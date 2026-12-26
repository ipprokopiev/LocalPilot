using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Automation;

partial class Pilot {
    sealed record DemoStep(PcOp Op,string Kind,string Name,string Key){
        public override string ToString()=>pcLabels[Op]+" · "+Name+(Op==PcOp.Fill?" (попитай при изпълнение)":"");
    }
    sealed record DemoRecipe(string Name,string Program,List<DemoStep> Steps){
        public override string ToString()=>Name+"  ·  "+Steps.Count;
    }
    static string DemoFile=>Path.Combine(root,"demonstrations.json");
    static bool DemoSafe(string text)=>!string.IsNullOrWhiteSpace(text)&&text.Length<=100&&!text.Any(char.IsControl)&&!SensitiveWebAction(text)&&
        !Regex.IsMatch(text,@"(?i)passw|passcode|secret|cvv|парол|пин код|номер на карта|\botp\b|форматирай|публикувай|публикува[нй]|pay now|publish|erase|shutdown|изключи компютъра|инсталирай|install\b|покупк|изпращ|заплащ|превод на пари");
    static void CheckDemo(DemoRecipe recipe){
        if(string.IsNullOrWhiteSpace(recipe.Name)||recipe.Name.Length>64||recipe.Name.Any(char.IsControl)||string.IsNullOrWhiteSpace(recipe.Program)||!Path.IsPathFullyQualified(recipe.Program)||recipe.Steps==null||recipe.Steps.Count is <1 or >60)
            throw BadChange("Задай име и от 1 до 60 стъпки за избраната програма.");
        foreach(var s in recipe.Steps){
            if(s==null||s.Key==null||s.Key.Length>128||!DemoSafe(s.Name)||s.Op is not (PcOp.Press or PcOp.Select or PcOp.Check or PcOp.Uncheck or PcOp.Fill)||
                s.Op==PcOp.Fill&&s.Kind!="Поле"||!WindowTests.Suitable(new(1,"",s.Kind,s.Name,true),s.Op))throw BadChange("Неподдържана или чувствителна стъпка.");
        }
    }
    static List<DemoRecipe> ReadDemos(){
        if(!File.Exists(DemoFile))return [];
        if(Linked(DemoFile)||new FileInfo(DemoFile).Length>4000000)throw BadChange("Провери файла с демонстрации.");
        var list=JsonSerializer.Deserialize<List<DemoRecipe>>(File.ReadAllText(DemoFile))??[];
        foreach(var recipe in list)CheckDemo(recipe);
        return list;
    }
    static void SaveDemos(List<DemoRecipe> recipes){
        if(recipes.Count>60||recipes.Select(x=>x.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=recipes.Count)throw BadChange("Използвай различни имена и до 60 демонстрации.");
        foreach(var recipe in recipes)CheckDemo(recipe);
        Directory.CreateDirectory(root);
        LocalStore.Write(DemoFile,recipes);
    }
    static string DemoProgram(DesktopTarget t){
        WindowTests.CheckTarget(t,default);
        using var p=Process.GetProcessById((int)t.Pid);
        return p.MainModule?.FileName??throw BadChange("Не мога да потвърдя програмата.");
    }
    static partial class WindowTests {
        public static bool DemoFocused(DesktopTarget t)=>GetForegroundWindow()==t.Handle;
        static string StableKey(string id)=>id.Length<=128&&id.Any(char.IsLetter)&&!id.Any(char.IsControl)?id:"";
        public static DemoStep DemoFromItem(PcElement item,PcOp op){
            if(!Suitable(item,op)||!DemoSafe(item.Name)||item.Tabs!=0)throw BadChange("Избери еднозначен елемент с безопасно име.");
            return new(op,item.Kind,item.Name,StableKey(item.Identity.Split('|',2).ElementAtOrDefault(1)??""));
        }
        public static async Task<PcElement> DemoMatch(DesktopTarget t,DemoStep step,CancellationToken ct){
            var list=await ControlsFor(t,ct);
            var hits=list.Where(e=>e.Tabs==0&&e.Kind==step.Kind&&e.Name==step.Name&&Suitable(e,step.Op)&&
                (step.Key==""||DemoFromItem(e,step.Op).Key==step.Key)).ToArray();
            if(hits.Length!=1)throw new IOException("Липсва еднозначен елемент „"+step.Name+"“. Провери прозореца.");
            return hits[0];
        }
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern nint WindowFromPoint(Point point);
        static (AutomationElement Element,DemoStep Step)? DemoAt(DesktopTarget t,Point p,CancellationToken ct){
            CheckTarget(t,ct);
            if(!DemoFocused(t)||!Belongs(t,WindowFromPoint(p)))return null;
            var el=AutomationElement.FromPoint(new System.Windows.Point(p.X,p.Y));
            for(int i=0;i<5&&el!=null;i++,el=TreeWalker.ControlViewWalker.GetParent(el)){
                var c=el.Current;
                if(c.ProcessId!=t.Pid||c.IsPassword||c.IsOffscreen||!c.IsEnabled||c.NativeWindowHandle==t.Handle)return null;
                if(!accessibleTypes.TryGetValue(c.ControlType,out var kind))continue;
                if(kind is "Поле" or "Документ")return null;
                string name=c.Name.Trim().Replace("&","");
                if(!DemoSafe(name)||!DemoSafe(name+" "+c.AutomationId))return null;
                var op=kind switch{"Бутон" or "Меню"=>PcOp.Press,"Отметка"=>PcOp.Check,_=>PcOp.Select};
                return (el,new(op,kind,name,StableKey(c.AutomationId)));
            }
            return null;
        }
        // Poll only the primary mouse button while the explicitly selected window has focus.
        // Screen positions are transient. Saved steps contain only the named UI control.
        public static Task RecordDemo(DesktopTarget t,Action<DemoStep> captured,Action ready,CancellationToken ct,Action<string>? skipped=null)=>
            Task.Factory.StartNew(()=>{
                CheckTarget(t,ct);
                bool down=false;
                (AutomationElement Element,DemoStep Step)? hit=null;
                Point start=default;
                ready();
                while(!ct.IsCancellationRequested){
                    Thread.Sleep(10);
                    if(!DemoFocused(t)){hit=null;down=false;continue;}
                    bool pressed=Control.MouseButtons==MouseButtons.Left;
                    if(pressed==down)continue;
                    down=pressed;
                    try{
                        if(pressed){
                            start=Cursor.Position;
                            hit=DemoAt(t,start,ct);
                            if(hit==null)skipped?.Invoke("Пропуснат клик · неподдържан или защитен елемент.");
                            continue;
                        }
                        if(hit is not {} action)continue;
                        hit=null;
                        var end=Cursor.Position;
                        if(Math.Abs(end.X-start.X)>8||Math.Abs(end.Y-start.Y)>8||!DemoFocused(t)||!Belongs(t,WindowFromPoint(end)))continue;
                        var step=action.Step;
                        if(step.Op==PcOp.Check){
                            Thread.Sleep(75);
                            if(action.Element.GetCurrentPattern(TogglePattern.Pattern) is not TogglePattern toggle||toggle.Current.ToggleState==ToggleState.Indeterminate)continue;
                            step=step with{Op=toggle.Current.ToggleState==ToggleState.On?PcOp.Check:PcOp.Uncheck};
                        }
                        CheckTarget(t,ct);
                        if(DemoFocused(t)&&!ct.IsCancellationRequested)captured(step);
                    }catch(OperationCanceledException)when(ct.IsCancellationRequested){break;}
                    catch(Exception e)when(e is ElementNotAvailableException or InvalidOperationException or System.Runtime.InteropServices.COMException){
                        hit=null;skipped?.Invoke("Елементът не е достъпен. Провери списъка.");
                    }
                }
            },ct,TaskCreationOptions.LongRunning,TaskScheduler.Default);
        public static async Task DemoAction(DesktopTarget target,DemoStep step,string value,CancellationToken ct){
            CheckTarget(target,ct);
            if(!DemoFocused(target))throw BadChange("Друго приложение е на преден план.");
            var element=await DemoMatch(target,step,ct);
            await UseControl(target,element,step.Op,value,ct,true);
        }
    }
}
