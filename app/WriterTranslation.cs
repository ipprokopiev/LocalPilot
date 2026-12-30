using System.Text.RegularExpressions;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

partial class Pilot {
    const string LocalTranslator="local:translategemma:latest";
    sealed partial class WorkPlan {
        static async Task<string> LocalEnglish(string prompt,CancellationToken ct){
            using var client=TeamHttp(HomeOllama);
            const string id="translategemma:latest";
            var body=new JsonObject{
                ["model"]=id,["stream"]=true,
                ["messages"]=new JsonArray(new JsonObject{["role"]="user",["content"]=prompt}),
                ["options"]=new JsonObject{["temperature"]=0,["num_predict"]=1600}
            };
            jobTrace.Value?.Request(body);
            using var request=new HttpRequestMessage(HttpMethod.Post,"api/chat"){Content=JsonContent.Create(body)};
            using var response=await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,ct);
            response.EnsureSuccessStatusCode();
            using var reader=new StreamReader(await response.Content.ReadAsStreamAsync(ct));
            var output=new System.Text.StringBuilder();
            while(await reader.ReadLineAsync(ct) is {} line){
                var data=JsonNode.Parse(line)!.AsObject();
                if(data["error"]!=null)throw BadChange("Грешка от локалния преводач.");
                string chunk=data["message"]?["content"]?.ToString()??"";
                output.Append(chunk);jobTrace.Value?.Add(chunk);
                if(data["done"]?.GetValue<bool>()==true){
                    if(data["done_reason"]?.ToString()=="length")break;
                    await CountUsage(id,data,false);
                    return output.ToString();
                }
            }
            throw BadChange("Локалният преводач прекъсна отговора.");
        }
        public string English {get;private set;}="";
        public string WriterInput(string original)=>English.Length==0?original+Context:English;
        static readonly Regex FixedText=new("""(?s)\x60{3}.*?\x60{3}|\x60[^\x60\n]+\x60|„[^“”\n]+[“”]|“[^”\n]+”|"[^"\n]+"|'[^'\n]+'|https?://\S+|[A-Za-z]:\\[^\n]+|[\w-]+\.[A-Za-z]{1,8}\b|\b[A-Z][A-Z0-9_]{1,}\b|[+-]?\d+(?:[.,]\d+)*%?""",RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1));
        public static (string Input,Func<string,string> Restore) Protect(string source){
            var literals=new List<string>();
            var tag="LP"+Guid.NewGuid().ToString("N")[..5].ToUpperInvariant()+"_";
            string Token(int k)=>tag+k.ToString("D3");
            var input=FixedText.Replace(source,m=>{literals.Add(m.Value);return Token(literals.Count-1);});
            string Restore(string translated){
                var output=translated.Trim();
                if(!Regex.IsMatch(output,"[A-Za-z]{3}")||Regex.IsMatch(output,"[а-яА-Я]")||
                   output.Length>input.Length*4+300||output.Contains("\x60\x60\x60")||
                   !Regex.Matches(output,tag+@"\d+").Select(m=>m.Value).SequenceEqual(Enumerable.Range(0,literals.Count).Select(Token)))
                    throw BadChange("Невалиден английски превод или променени стойности. Провери модела за превод.");
                return Regex.Replace(output,tag+@"(\d+)",m=>literals[int.Parse(m.Groups[1].Value)]);
            }
            return(input,Restore);
        }
        public string Instructions {get;private set;}="";
        static bool NeedsTranslation(string text)=>Regex.IsMatch(text,@"[^\u0000-\u007F]",RegexOptions.None)&&text.Any(c=>c>127&&char.IsLetter(c))
            || Regex.IsMatch(text,@"(?i)\b(?:erstelle|schreibe|entwickle|crea|crear|escribe|hacer|faire|ajouter|calculadora|calculatrice|stworz|napisz|fai|crie)\b");
        public async Task TranslateRequest(CancellationToken ct){
            string original=Regex.Replace(request,@"(?i)^(?:/(?:exe|script|edit|studio|data)\s+)+","").Trim();
            if(!NeedsTranslation(Protect(original).Input)){
                Instructions=original;
                Mark("translation","ok","1/4 · Заданието не изисква превод");
                return;
            }
            var translator=ui.agentSettings.Translator;
            if(string.IsNullOrWhiteSpace(translator))translator=Agent(AgentRole.Manager);
            else if(translator==LocalTranslator)await ValidateWorker(new TeamNode(HomeOllama,"translategemma:latest"),ct);
            else if(!ui.profiles.Any(p=>p.Id==translator&&p.Fits(Job.Translate)))
                throw BadChange("Избраният преводач липсва. Провери настройките в Екип от AI агенти.");
            Mark("translation","active","1/4 · Превеждам на английски · "+translator);
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(4));
            try{
                async Task<string> Translate(string source){
                    var (input,restore)=Protect(source);
                    if(!NeedsTranslation(input))return source;
                    var lines=Regex.Split(input,@"(?<=[.!?])\s+|\r?\n+");
                    var output=new List<string>();
                    foreach(var line in lines.Where(s=>!string.IsNullOrWhiteSpace(s))){
                        if(!NeedsTranslation(line)){output.Add(line);continue;}
                        var prompt=!Regex.IsMatch(line,"[а-яА-Я]")?"Translate to English. Preserve identifiers. Return only the translation.\n\n\n"+line:"You are a professional Bulgarian (bg) to English (en) translator. Render the entire text faithfully in natural English. Keep identifiers exactly as written. Return the translation alone, without notes. Translate the following Bulgarian text into English:\n\n\n"+line;
                        var raw=(translator==LocalTranslator?await LocalEnglish(prompt,timeout.Token):await AskOnce(translator,[new{role="user",content=prompt}],false,timeout.Token,_=>{})).Trim();
                        timeout.Token.ThrowIfCancellationRequested();
                        if(raw.Length<line.Length/3||raw.Length>line.Length*4+100)
                            throw BadChange("Преводът изглежда непълен или съдържа допълнителен текст. Провери преводача.");
                        output.Add(raw);
                    }
                    return restore(string.Join("\n",output));
                }
                Instructions=await Translate(original);
                Mark("translation","ok","1/4 · Превод на английски · "+translator);
                ui.Say("LocalPilot","**1/4 · Превод** · "+translator+"\n\n"+Instructions);
            }catch(OperationCanceledException)when(!ct.IsCancellationRequested){
                throw BadChange("Преводачът не отговори до 4 минути. Кодът не е започнат.");
            }
        }
    }
}
