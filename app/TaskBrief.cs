using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

partial class Pilot {
    static partial void TraceBrief(string raw);
    sealed partial class WorkPlan {
        public string Brief {get;private set;}="";
        public string BriefModel {get;private set;}="";
        const string BriefSchema="""
        {"type":"object","properties":{
          "Goal":{"type":"string","maxLength":220},
          "Behavior":{"type":"string","maxLength":210},
          "Implementation":{"type":"string","maxLength":240},
          "Acceptance":{"type":"object","properties":{"input":{"type":"string","minLength":1,"maxLength":130},"expected":{"type":"string","minLength":1,"maxLength":130}},"required":["input","expected"],"additionalProperties":false}},
          "required":["Goal","Behavior","Implementation","Acceptance"],"additionalProperties":false}
        """;
        public static string ReadBrief(string raw){
            var obj=JsonNode.Parse(raw) as JsonObject;
            if(obj==null)return "";
            if(obj["Acceptance"] is not JsonObject test||test["input"] is not JsonValue a||test["expected"] is not JsonValue b||
                !a.TryGetValue<string>(out var input)||!b.TryGetValue<string>(out var expected)||
                string.IsNullOrWhiteSpace(input)||string.IsNullOrWhiteSpace(expected)||input.TrimEnd().EndsWith(':')||expected.TrimEnd().EndsWith(':'))return "";
            obj["Acceptance"]="Input: "+input.Trim()+" → Expected: "+expected.Trim();
            var parts=new List<string>();
            foreach(var name in new[]{"Goal","Behavior","Implementation","Acceptance"}){
                if(obj[name] is not JsonValue v||!v.TryGetValue<string>(out var s))return "";
                var text=Regex.Replace(s,@"\s+"," ").Trim();
                text=Regex.Replace(text,@"^\d+[.)]\s+","");
                var sentences=Regex.Split(text,@"(?<=[.!?])\s+");
                var cap=name switch{"Goal"=>220,"Behavior"=>210,"Implementation"=>240,_=>300};
                if(text.Length>=cap-4&&!Regex.IsMatch(text,@"[.!?]$")){
                    if(sentences.Length==1)return "";
                    sentences=sentences[..^1];
                }
                text=string.Join(" ",sentences.Distinct(StringComparer.OrdinalIgnoreCase));
                if(text.EndsWith(':')||Regex.IsMatch(text,@"(?i)\b(?:labeled|labelled|with|for|and|the|of|to|a|an)$")||text.Length is <6 or >550||text.Contains("```")||text.Contains("@test")||text.StartsWith('/')||
                   Regex.IsMatch(text,@"(?i)\b(?:using System|static void|public class|class Program)\b")||
                   parts.Contains(text,StringComparer.OrdinalIgnoreCase))return "";
                if(Regex.IsMatch(text,@"(?i)\b(?:создайте|используйте|для|кнопк[аиу]|пользователь|количество товара)\b")||
                   Regex.IsMatch(text,@"(?i)(\b[\p{L}\d ,]{24,100}[.!?])\s*\1",RegexOptions.None,TimeSpan.FromMilliseconds(100)))return "";
                parts.Add(text);
            }
            return $"**Goal**\n{parts[0]}\n\n**Behavior**\n{parts[1]}\n\n**Implementation**\n{parts[2]}\n\n**Acceptance test**\n{parts[3]}";
        }
        async Task ExpandTask(bool edit,Script? script,CancellationToken ct){
            var planner=Agent(AgentRole.Manager);
            string platform=script?.Runtime??(edit?"existing project":Terminal?"console": "Windows Forms");
            const string system="Expand the user's software task in English. Answer in JSON. Give three different short sentences: user goal, behavior, implementation. Acceptance: provide actual sample input and exact expected output. Never enumerate buttons in the acceptance test. Preserve all requirements, exact labels and values. No source code or additional features.";
            var input=Instructions;
            for(int i=1;i<=2;i++){
                Mark("plan","active",$"2/4 · Разписвам заданието · {planner} · {i}/2");
                using var limit=CancellationTokenSource.CreateLinkedTokenSource(ct);
                limit.CancelAfter(TimeSpan.FromMinutes(2));
                try{
                    var format=JsonNode.Parse(BriefSchema)!;
                    var raw=await Ask(planner,[new{role="system",content=system},new{role="user",content=platform+"\n"+input+(i==2?"\nUse four distinct short descriptions without code.":"")}],false,limit.Token,_=>{},format,true);
                    TraceBrief(raw);
                    Brief=ReadBrief(raw);
                }catch(Exception e)when(e is JsonException or InvalidDataException or RegexMatchTimeoutException){}catch(OperationCanceledException)when(!ct.IsCancellationRequested){}
                ct.ThrowIfCancellationRequested();
                if(Brief=="")continue;
                BriefModel=planner;
                Context="\nAdvisory design only. The original request takes precedence. Examples are tests, never hardcode them.\n"+Brief+"\n";
                Mark("plan","ok","2/4 · Разширено задание · "+planner);
                ui.Say("LocalPilot","**2/4 · Разширено задание** · "+planner+"\n\n"+Brief);
                return;
            }
            throw BadChange("Моделът не върна пълно задание след два опита. Не съм започнал да пиша код.");
        }
    }
}
