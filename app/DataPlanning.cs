using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

partial class Pilot {
    sealed partial class WorkPlan {
        public string[] AutoChecks {get;private set;}=[];
        async Task<DataSpec> PlanData(string goal,TeamNode worker,Action<string> tell,CancellationToken ct){
            var schema=JsonNode.Parse("""
            {"type":"object","properties":{
              "title":{"type":"string","maxLength":32},"key":{"type":"string","pattern":"^[А-Яа-я][А-Яа-я ]{1,18}$"},"amount":{"type":"string","pattern":"^[А-Яа-я][А-Яа-я ]{1,18}$"},
              "actions":{"type":"object","properties":{},"additionalProperties":false}},
             "required":["title","key","amount","actions"],"additionalProperties":false}
            """)!;
            var available=new List<string>{"add","subtract","read"};
            if(Regex.IsMatch(goal,@"(?i)задай|задава|замени|\bset\b|overwrite"))available.Add("set");
            if(Regex.IsMatch(goal,@"(?i)нулира|нулирай|изчист|reset|clear"))available.Add("clear");
            var list=schema["properties"]!["actions"]!;
            list["required"]=JsonSerializer.SerializeToNode(available);
            var labels=new Dictionary<string,string[]>{
                ["add"]=["Добави","Приеми","Увеличи","Приход","Вход"],
                ["subtract"]=["Изпиши","Намали","Изход","Разход","Извади"],
                ["read"]=["Покажи","Справка","Провери"],["set"]=["Задай"],["clear"]=["Нулирай"]
            };
            foreach(var op in available)
                list["properties"]![op]=new JsonObject{["type"]="string",["enum"]=JsonSerializer.SerializeToNode(labels[op].Append("skip").ToArray())};
            const string system="Design a desktop app for a single nonnegative integer balance per text key. Return a JSON plan. title, key and amount must be short distinct Bulgarian UI labels, not values. For each requested action select the button caption. Choose skip if not requested. add increases, subtract decreases, read shows balance, set overwrites, clear resets. Never use code.";
            string feedback="";
            for(int i=1;i<=3;i++){
                tell($"Планирам интерфейс и действия · {worker.Label()} · {i}/3");
                var design=WriterInput(goal);
                var raw=await TeamRequest(worker,system,design+feedback,ct,schema.DeepClone(),kind:"План");
                TraceDataChoice("План",design+feedback,raw);
                try{
                    var obj=JsonNode.Parse(raw)!.AsObject();
                    string Label(JsonNode? n,int max=20){
                        string text=n?.GetValue<string>().Trim()??"";
                        if(text.Length<1||text.Length>max||!Regex.IsMatch(text,@"^[\p{L}\d][\p{L}\d ._-]*$"))throw new InvalidDataException();
                        return text;
                    }
                    var title=Label(obj["title"],32);
                    string[] fields=[Label(obj["key"]),Label(obj["amount"])];
                    var choices=obj["actions"] as JsonObject??throw new InvalidDataException();
                    var actions=available.Select(op=>new Operation(Label(choices[op],14),op)).Where(a=>a.Caption!="skip").ToArray();
                    if(fields.Any(s=>!Regex.IsMatch(s,"[а-яА-Я]")&&s!="SKU")){feedback="\nWrite all labels in Bulgarian Cyrillic only.";continue;}
                    if(actions.Length is <1 or >5||actions.Any(a=>!available.Contains(a.Op)||!labels[a.Op].Contains(a.Caption))||
                        actions.DistinctBy(a=>a.Op).Count()!=actions.Length||fields.Concat(actions.Select(a=>a.Caption)).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=actions.Length+2)
                        throw new InvalidDataException();
                    var prompts=new List<string>();
                    foreach(var (pattern,op) in new[]{(@"приема[йм]|добав|увелич|постъп|increase|receive","add"),(@"изпис|намаля|изваж|намали|decrease|subtract","subtract"),(@"покажи|показва|справк|display|show","read")}){
                        if(Regex.IsMatch(goal,pattern,RegexOptions.IgnoreCase)&&!actions.Any(a=>a.Op==op))prompts.Add(op);
                    }
                    if(prompts.Count>0){feedback="\nMissing requested operations: "+string.Join(", ",prompts);continue;}
                    var spec=new DataSpec("data.db",title,fields,actions);
                    AutoChecks=DataChecks(actions);
                    tell($"План на модела · {title} · {string.Join(", ",fields)} · "+string.Join(", ",actions.Select(a=>a.Caption+" → "+a.Op)));
                    tell($"LocalPilot подготви {AutoChecks.Length} проверки за действията.");
                    return spec;
                }catch(Exception e)when(e is InvalidDataException or InvalidOperationException or JsonException){
                    feedback="\nUse unique short labels (max 14 letters per button), no punctuation or duplicate actions.";
                }
            }
            throw BadChange("Моделът не върна валиден план за числови наличности. Уточни действията или използвай /exe за свободно програмиране.");
        }
        static string[] DataChecks(Operation[] actions){
            var seed=actions.FirstOrDefault(a=>a.Op is "add" or "set");
            var tests=new List<string>();
            foreach(var a in actions){
                var prefix=seed==null?"":"A|10|"+seed.Caption+"; ";
                var initial=seed==null?0:10;
                string result=a.Op switch{"read"=>initial.ToString(),"clear"=>"0","set"=>"3","add"=>(initial+3).ToString(),"subtract"=>initial==0?"ERROR":"7",_=>throw new InvalidDataException()};
                tests.Add($"@test {prefix}A|3|{a.Caption} => {result}");
                if(a.Op=="subtract"&&seed!=null)tests.Add($"@test {prefix}A|11|{a.Caption} => ERROR");
            }
            return tests.ToArray();
        }
    }
}
