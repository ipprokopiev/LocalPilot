using System.Diagnostics;
using System.Text.RegularExpressions;

partial class Pilot {
    enum LaunchState { Starting, WaitingForWindow, Settling, NoWindow, Dialog, NotResponding, Ready, EarlyExit, LaunchError }
    sealed record StartupFailure(LaunchState Reason,int? ExitCode){
        public string Description=>Reason switch{
            LaunchState.EarlyExit when ExitCode==0=>"Приложението приключи с код 0 преди теста. Провери Main, Application.Run и затварянето при стартиране.",
            LaunchState.EarlyExit=>$"Приложението спря преди теста с код 0x{ExitCode:X8}.",
            LaunchState.NoWindow=>"Не открих главен прозорец в рамките на теста.",
            LaunchState.Dialog=>"Появи се диалог вместо главния прозорец.",
            LaunchState.NotResponding=>"Началният прозорец е недостъпен или не отговаря.",
            _=>"Тестът не стигна до работещ прозорец."
        };
    }

    sealed class RetryWatch {
        StartupFailure? last;
        int repeated,invalid;
        readonly HashSet<(string reviewer,int methodLine,string issue)> methods=new();
        public bool NewMethod(string reviewer,int line,string issue)=>methods.Add((reviewer,line,issue));
        public bool Startup(StartupFailure? problem){
            if(problem==null){last=null;repeated=0;return false;}
            repeated=problem==last?repeated+1:1;
            last=problem;
            return repeated==2 || repeated>2 && (repeated-2)%5==0;
        }
        public bool Invalid()=>++invalid%10==0;
        public void Applied()=>invalid=0;
    }
    sealed partial class WorkPlan {
        public bool Retry(string reason){
            Diagnostics.Pause();
            Show("Няма напредък · изчаквам избор");
            var retry=ui.AskUser(Notice.Access,"Да продължа ли с поправките?",
                reason+" Можеш да спреш и да отвориш диагностиката с F12. Черновата остава в проекта.",
                "Продължи","Без пренаписване на целия файл");
            if(!retry)ui.active?.Cancel();
            return retry;
        }
    }

    sealed partial class Diagnostics {
        internal static void Pause()=>Event("repair.pause");
        internal static void Launched(LaunchState phase,long ms,int? exit=null,int buttons=0,int fields=0){
            string status=exit.HasValue?$"0x{exit.Value:X8}":"none";
            Event($"test.launch state={phase} elapsedMs={ms} exit={status} buttons={buttons} fields={fields}");
        }
        internal static void Test(TestResult test){
            var reason=test.Startup?.Reason.ToString()??(test.Passed?"passed":
                test.Failure.StartsWith("Layout:")?"layout":test.Summary=="Непълен интерфейс"?"missingControls":"assertion");
            Event($"test.result reason={reason} failures={test.FailCount}");
        }
        internal static void RepairMode(int line,bool method,int team,bool analysis=false)=>
            Event($"repair.target mode={(analysis?"analysis":method?"method":"lines")} line={line} models={team}");
        internal static void Decision(int phase,int count,bool improved,bool retained)=>
            Event($"repair.evaluate stage={(phase==0?"runtime":phase==1?"compiler":"syntax")} errors={count} improved={improved} retained={retained}");
        internal static void Rejection(Exception error){
            var reason=error switch{
                System.Text.Json.JsonException=>"invalidJson",
                HttpRequestException=>"modelRequest",
                InvalidDataException e when e.Message.Contains("вече е проверен")=>"alreadyChecked",
                InvalidDataException e when e.Message.Contains("не съвпада")=>"sourceMismatch",
                InvalidDataException e when e.Message.Contains("синтаксиса")=>"syntax",
                InvalidDataException e when e.Message.Contains("Няма ограничена")=>"noChange",
                InvalidDataException e when e.Message.Contains("номер на ред")=>"invalidLine",
                _=>"invalidProposal"
            };
            Event("repair.reject reason="+reason);
        }
        internal static void CompilerLocations(string output){
            var entries=Regex.Matches(output,@"(?i)(?:^|[\\/])(?:Program|Module\d{2}_[A-Za-z0-9_]+)\.cs\((\d{1,7}),(\d{1,7})\):\s+error\s+((?:CS|LP)\d{3,5})\b",RegexOptions.Multiline)
                .Select(m=>$"{m.Groups[3].Value}@{m.Groups[1].Value},{m.Groups[2].Value}").Distinct().Take(8).ToArray();
            if(entries.Length>0)Event("compiler.locations "+string.Join(" ",entries));
        }
    }
}
