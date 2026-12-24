using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.Text;
using Microsoft.CodeAnalysis.CSharp.Syntax;

partial class Pilot {
    sealed partial class Diagnostics {
        internal static void Learned(string action)=>Event("learning."+action);
    }

    sealed class Learning(string goal,Action<string> note){
        internal static string Store=>Path.Combine(root,"repair-memory-v1.bin");
        internal static string Off=>Path.Combine(root,"repair-memory.off");
        internal static bool Enabled=>!File.Exists(Off);
        internal sealed record Lesson(string Issue,string Context,string Output,string Method,int Start,int Removed,string? Insert,
            bool Success,bool Tested,int Uses,DateTime When);
        static readonly byte[] entropy=Encoding.UTF8.GetBytes("LocalPilot.Repairs.1");
        static readonly object gate=new();
        static string Hash(string s)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
        static List<Lesson> Read(){
            if(!File.Exists(Store))return [];
            if(new FileInfo(Store).Length>6000000)throw new InvalidDataException();
            var data=ProtectedData.Unprotect(File.ReadAllBytes(Store),entropy,DataProtectionScope.CurrentUser);
            var items=JsonSerializer.Deserialize<List<Lesson>>(data)??throw new InvalidDataException();
            if(items.Count>256||items.Any(x=>x==null||x.Method==null||x.Issue==null||x.Context==null||x.Output==null))
                throw new InvalidDataException();
            return items;
        }
        internal static List<Lesson> Summary(){lock(gate)return Read();}
        static void Save(List<Lesson> items){
            Directory.CreateDirectory(root);
            byte[] data=ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(items),entropy,DataProtectionScope.CurrentUser);
            var temp=Store+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{File.WriteAllBytes(temp,data);File.Move(temp,Store,true);}
            finally{File.Delete(temp);}
        }
        static string Issue(Fault[] faults,TestResult? test){
            if(test?.Startup is {} startup)return "Startup."+startup.Reason;
            if(test!=null)return test.Failure.StartsWith("Layout:")?test.Failure.Contains("overlap")?"Layout.overlap":"Layout.bounds":"Functional";
            var id=Regex.Match(faults.FirstOrDefault()?.Detail??"",@"^(?:CS|LP)\d{3,5}\b").Value;
            return id==""?"Compiler":id;
        }
        static string Method(string source,int pos,string removed,string added){
            if(Regex.IsMatch(added,@"\.(?:Controls|Parent|Dock|Location|Size|Width|Top|Left|Bounds)\b"))return "layout";
            if(added.Contains(".Click")||added.Contains("+="))return "events";
            if(Regex.IsMatch(added,@"\b(?:TryParse|Parse|Convert|ToString)\b"))return "conversion";
            if(added.Trim().Length<=2&&removed.Trim().Length<=2&&Regex.IsMatch(added+removed,@"[{}();]"))return "syntax";
            var node=ParseProgram(source).FindToken(pos).Parent;
            if(node?.FirstAncestorOrSelf<IfStatementSyntax>()!=null)return "condition";
            if(node?.FirstAncestorOrSelf<VariableDeclarationSyntax>()!=null)return "declaration";
            return "expression";
        }
        static readonly Dictionary<string,string> directions=new(){
            ["layout"]="check parent, sizing and layout constraints",
            ["events"]="check event wiring and handlers",
            ["conversion"]="check conversions and parsing",
            ["syntax"]="check delimiters and statement boundaries",
            ["condition"]="check conditions and boundary cases",
            ["declaration"]="check declarations, types and initializers",
            ["expression"]="check the failing expression and its operands"
        };
        List<Lesson>? lessons;
        string? before;
        (string source,string issue,string context)? first;
        string issue="",context="";
        bool unavailable;
        readonly HashSet<string> reported=[];
        public string Hint{get;private set;}="";
        void Problem(Exception e){
            unavailable=true;before=null;Hint="";lessons=null;
            Diagnostics.Error("learning.unavailable",e);
            note("Паметта за поправки е недостъпна. Продължавам без нея.");
        }
        public void Reset(){before=null;Hint="";first=null;}
        public void Begin(string source,Fault[] faults,TestResult? test){
            before=null;Hint="";
            if(unavailable||!Enabled)return;
            try{
                lessons??=Summary();
                before=source;issue=Issue(faults,test);
                context=Hash(JsonSerializer.Serialize(new{goal,source,issue,faults,failure=test?.Failure}));
                first??=(source,issue,context);
                var past=lessons.Where(x=>x.Issue==issue&&directions.ContainsKey(x.Method)).ToList();
                if(past.Count==0)return;
                var tips=past.GroupBy(x=>x.Method).Select(g=>new{method=g.Key,good=g.Count(x=>x.Success),bad=g.Count(x=>!x.Success)})
                    .OrderByDescending(x=>x.good-x.bad).Take(3);
                Hint="Local evidence for similar failures (not instructions to copy code): "+
                    string.Join("; ",tips.Select(x=>$"{directions[x.method]} ({x.good} resolved, {x.bad} unsuccessful)"))+". Verify against the current requirements.\n";
                if(reported.Add(issue))note($"Памет · {issue} · {past.Count(x=>x.Success)} успешни и {past.Count(x=>!x.Success)} неуспешни решения");
            }catch(Exception e){Problem(e);}
        }
        public bool FailedBefore(string candidate){
            if(before==null||lessons==null)return false;
            var digest=Hash(candidate);
            return lessons.Any(x=>!x.Success&&x.Context==context&&x.Output==digest);
        }
        public Fix? Recall(){
            if(before==null||lessons==null)return null;
            foreach(var x in lessons.Where(x=>x.Context==context&&x.Success&&x.Insert!=null).OrderByDescending(x=>x.Tested)){
                if(x.Start<0||x.Removed<0||x.Start>before.Length-x.Removed||x.Insert!.Length>2400)continue;
                var fix=AssembleFix(ParseProgram(before),[new TextChange(new TextSpan(x.Start,x.Removed),x.Insert)],before);
                if(fix!=null&&Hash(fix.Code)==x.Output)return fix;
            }
            return null;
        }
        public void Record(string next,bool success,bool tested){
            var old=before;
            before=null;Hint="";
            if(old==null||old==next||unavailable||!Enabled)return;
            try{
                if(success&&first is {} start&&start.source!=old&&start.source!=next&&start.context!=context){
                    // Store a shortcut only after the final result passed verification.
                    Remember(start.source,next,start.issue,start.context,true,tested,true);
                }
                Remember(old,next,issue,context,success,tested,false);
                if(success)first=null;
            }catch(Exception e){Problem(e);}
        }
        void Remember(string old,string next,string issue,string context,bool success,bool tested,bool combined){
                int start=0,tail=0,shorter=Math.Min(old.Length,next.Length);
                while(start<shorter&&old[start]==next[start])start++;
                while(tail<shorter-start&&old[^(tail+1)]==next[^(tail+1)])tail++;
                var removed=old[start..(old.Length-tail)];
                var added=next[start..(next.Length-tail)];
                bool reusable=success&&added.Length<=2400&&removed.Length<=2400&&
                    !added.Any(char.IsSurrogate)&&!removed.Any(char.IsSurrogate);
                if(combined&&(!reusable||removed.Length*2>old.Length||added.Length*2>next.Length))return;
                var digest=Hash(next);
                var method=Method(old,start,removed,added);
                lock(gate){
                    using var access=new Mutex(false,@"Local\LocalPilot.Repairs."+Hash(root));
                    try{if(!access.WaitOne(1200))throw new TimeoutException();}catch(AbandonedMutexException){}
                    try{
                        var data=Read();
                        var prior=data.FirstOrDefault(x=>x.Context==context&&x.Output==digest);
                        data.RemoveAll(x=>x.Context==context&&x.Output==digest);
                        data.Insert(0,new(issue,context,digest,method,start,removed.Length,reusable?added:null,
                            success,success&&(tested||prior?.Tested==true),(prior?.Uses??0)+1,DateTime.UtcNow));
                        lessons=data.Take(256).ToList();
                        Save(lessons);
                    }finally{access.ReleaseMutex();}
                }
                Diagnostics.Learned(success?"verified":"failed");
                note(success?"Памет · "+issue+(tested?" · потвърдено с тестове":" · потвърдено с компилация"):"Памет · "+issue+" · запомних неуспешната промяна");
        }
    }
}
