using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

partial class Pilot {
    sealed partial class WorkPlan {
        public string Specification {get;private set;}="";
        public static string[] NamedButtons(string input){
            var match=Regex.Match(input,@"(?i)\bbuttons\s*(?:for\b|:)\s*([^.!?;\n]+)");
            if(!match.Success)return [];
            var names=Regex.Split(match.Groups[1].Value,@"(?i)\s*,\s*(?:and\s+)?|\s+and\s+")
                .Select(s=>s.Trim().Trim('"','„','“','”')).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            return names.Length is >=2 and <=32&&names.All(n=>n.Length is >0 and <=45)?names:[];
        }
        static JsonObject FunctionalDesignSchema(bool buttons,string[] names){
            JsonObject Section(int min)=>new(){
                ["type"]="array",["minItems"]=min,["items"]=JsonNode.Parse("""
                {"type":"object","properties":{"name":{"type":"string","minLength":1},"action":{"type":"string","minLength":5},"expected":{"type":"string","minLength":3}},"required":["name","action","expected"],"additionalProperties":false}
                """)
            };
            var controls=Section(buttons?1:0);
            if(names.Length>0){
                var fields=new JsonObject();
                var required=new JsonArray();
                foreach(var name in names){
                    fields[name]=controls["items"]!.DeepClone();
                    required.Add(name);
                }
                controls=new(){["type"]="object",["properties"]=fields,["required"]=required,["additionalProperties"]=false};
            }
            return new(){["type"]="object",["properties"]=new JsonObject{["functions"]=Section(1),["buttons"]=controls},
                ["required"]=new JsonArray("functions","buttons"),["additionalProperties"]=false};
        }
        public static string ReadDesign(string raw,bool buttons,params string[] names){
            if(JsonNode.Parse(raw) is not JsonObject obj)return "";
            if(names.Length>0){
                if(obj["buttons"] is not JsonObject fields||names.Any(n=>fields[n] is not JsonObject))return "";
                obj["buttons"]=new JsonArray(names.Select(n=>fields[n]!.DeepClone()).ToArray());
            }
            var result=new List<string>();
            foreach(var key in new[]{"functions","buttons"}){
                if(obj[key] is not JsonArray list||list.Count==0&&(key=="functions"||buttons))return "";
                var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                result.Add(key=="buttons"?"**Buttons**":"**Functions**");
                if(list.Count==0)result.Add("No button changes.");
                foreach(var item in list){
                    if(item is not JsonObject row)return "";
                    string Field(string name)=>row[name] is JsonValue v&&v.TryGetValue<string>(out var text)?Regex.Replace(text,@"\s+"," ").Trim():"";
                    var name=Field("name");var action=Field("action");var expected=Field("expected");
                    if(!seen.Add(name)||name.Length==0||action.Length<5||expected.Length<3||action==expected||
                        (name+action+expected).Contains("\x60\x60\x60"))return "";
                    var prefix=key=="buttons"&&names.Length>0?names[seen.Count-1]+" · ":"";
                    result.Add($"- {prefix}{name} — {action} → {expected}");
                }
            }
            return string.Join("\n",result);
        }
        async Task DesignTask(bool edit,Script? script,CancellationToken ct){
            var platform=script?.Runtime??(edit?"existing project":Terminal?"console":"Windows Forms");
            var buttons=Regex.IsMatch(Instructions,@"(?i)\bbuttons?\b")&&!Regex.IsMatch(Instructions,@"(?i)\b(?:no|without|remove all) (?:any )?buttons?\b");
            var names=buttons?NamedButtons(Instructions):[];
            const string system="Write the detailed software specification in English, not code. Keep functions high-level. Do not list buttons in functions. Cover every requested function and every button. For each function give name, input and behavior in action, and a testable expected result including error handling. For each button give its short visible caption in name. Describe runtime behavior only: action MUST start with Click. Give the resulting visible state in expected. Do not describe adding buttons or wiring handlers. Group only identical digit keys as 0-9. Preserve requested labels and numbers. No invented features. No buttons for non-UI tasks. Keep each entry concise. JSON only.";
            string input=platform+"\nRequest (authoritative): "+Instructions+"\nExpanded brief:\n"+Brief;
            for(int i=1;i<=2;i++){
                Mark("spec","active",$"3/4 · Описвам функциите и бутоните · {Architect} · {i}/2");
                using var limit=CancellationTokenSource.CreateLinkedTokenSource(ct);
                limit.CancelAfter(TimeSpan.FromMinutes(4));
                try{
                    var raw=await Ask(Architect,[new{role="system",content=system},new{role="user",content=input}],false,limit.Token,_=>{},FunctionalDesignSchema(buttons,names),true);
                    TraceBrief(raw);
                    Specification=ReadDesign(raw,buttons,names);
                }catch(Exception e)when(e is JsonException or InvalidDataException){}catch(OperationCanceledException)when(!ct.IsCancellationRequested){}
                ct.ThrowIfCancellationRequested();
                if(Specification==""){
                    input+="\nRetry: use unique names, complete action and expected result for each entry, no repetition.";
                    continue;
                }
                Context+="\nDetailed specification:\n"+Specification+"\n";
                English="Implement this request. Preserve literal strings and requested UI language. Default UI language: Bulgarian.\n"+Instructions+Context;
                Mark("spec","ok","3/4 · Функции и бутони · "+Architect);
                ui.Say("LocalPilot","**3/4 · Проект на приложението** · "+Architect+"\n\n"+Specification);
                return;
            }
            throw BadChange("Липсва пълен проект с функции и действия след два опита. Програмирането не е започнало.");
        }
    }
}
