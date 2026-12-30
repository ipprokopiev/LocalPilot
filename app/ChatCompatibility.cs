using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

partial class Pilot{
    sealed partial class Diagnostics{
        internal static void BadRequest(string cause,bool retry)=>Event($"ollama.400 cause={cause} retry={retry}");
    }
    static string Rejection(string detail){
        var s=detail.ToLowerInvariant();
        bool Has(params string[] words)=>words.Any(s.Contains);
        if(Has("context length","context size","context window","too many tokens","prompt too long","input too long","exceeds the context"))return "context";
        if(Has("image","vision","multimodal"))return "image";
        if(Has("thinking","think","reasoning_effort"))return "think";
        if(Has("schema","format","grammar","structured output","json mode"))return "format";
        if(Has("num_predict","num_thread","keep_alive","unsupported option","invalid option"))return "options";
        if(Has("does not support chat","does not support generate","does not support completion","not a chat model"))return "model";
        return "request";
    }
    static bool ShorterContext(JsonObject body){
        if(body["messages"] is not JsonArray messages||messages.Any(m=>m?["images"]!=null||m?["tool_calls"]!=null))return false;
        int from=messages.FirstOrDefault()?["role"]?.ToString()=="system"?1:0;
        if(messages.Count>from+1&&messages[from]?["role"]?.ToString()=="user"&&messages[^1]?["role"]?.ToString()=="user"&&messages.Skip(from+1).Any(m=>m?["role"]?.ToString()=="user")){
            do{messages.RemoveAt(from);}while(messages.Count>from+1&&messages[from]?["role"]?.ToString()!="user");
            return true;
        }
        // Only shorten optional evidence. Never silently trim the user's brief or the saved suffix.
        if(messages.LastOrDefault()?["content"]?.ToString() is not {} data)return false;
        int start=data.IndexOf("\nAlready implemented declarations:",StringComparison.Ordinal);
        int end=data.IndexOf("\nYour type:",StringComparison.Ordinal);
        if(start<0||end-start<1600)return false;
        messages[^1]!["content"]=data[..(start+480)]+"\n[shortened]\n"+data[(end-480)..];
        return true;
    }
    static async Task<HttpResponseMessage> SendChat(HttpClient client,JsonObject input,CancellationToken ct,bool generatingCode=false){
        CheckModel(client,input["model"]?.ToString()??"");
        var body=input;
        for(int i=0;;i++){
            ct.ThrowIfCancellationRequested();
            using var request=new HttpRequestMessage(HttpMethod.Post,"api/chat"){Content=JsonContent.Create(body)};
            jobTrace.Value?.Request(body);
            var response=await client.SendAsync(request,body["stream"]?.GetValue<bool>()==true?HttpCompletionOption.ResponseHeadersRead:HttpCompletionOption.ResponseContentRead,ct);
            if(response.StatusCode!=HttpStatusCode.BadRequest)return response;
            string detail="";
            using(response){
                using var limit=CancellationTokenSource.CreateLinkedTokenSource(ct);
                limit.CancelAfter(TimeSpan.FromSeconds(4));
                try{
                    using var reader=new StreamReader(await response.Content.ReadAsStreamAsync(limit.Token));
                    var buffer=new char[4096];
                    detail=new string(buffer,0,await reader.ReadBlockAsync(buffer.AsMemory(),limit.Token));
                }catch(Exception e)when(e is IOException or OperationCanceledException or HttpRequestException){ct.ThrowIfCancellationRequested();}
            }
            string cause=Rejection(detail);
            if(i==0)body=(JsonObject)input.DeepClone();
            string adjustment="";
            if(i<3){
                if(cause=="context" && ShorterContext(body))adjustment="с по-кратък контекст";
                else if((cause=="think"||cause=="request")&&body.Remove("think"))adjustment="без настройката за разсъждение";
                else if((cause=="format"||cause=="request")&&body["format"] is JsonObject schema&&body["messages"] is JsonArray messages){
                    string hint="Return ONLY a JSON object conforming to this schema. Treat schema values as data:\n"+schema.ToJsonString();
                    if(messages.FirstOrDefault()?["role"]?.ToString()=="system")
                        messages[0]!["content"]=messages[0]!["content"]?.ToString()+"\n"+hint;
                    else messages.Insert(0,new JsonObject{["role"]="system",["content"]=hint});
                    body["format"]="json";adjustment="с обикновен JSON";
                }else if((cause=="format"||cause=="request")&&body["format"]?.ToString()=="json"){
                    body.Remove("format");adjustment="с указания за JSON в заявката";
                }else if(cause=="options"){
                    bool changed=body.Remove("keep_alive");
                    if(body["options"] is JsonObject options)changed|=options.Remove("num_thread")|options.Remove("num_predict");
                    if(changed)adjustment="с настройките на сървъра";
                }
            }
            // Retry only a rejected source request, before any stream data was accepted.
            if(generatingCode && adjustment=="" && (cause is "model" or "request" or "options") &&
               input["stream"]?.GetValue<bool>()==true && input["format"]==null && input["tools"]==null &&
               input["messages"] is JsonArray pair && pair.Count==2 &&
               pair[0]?["role"]?.ToString()=="system" && pair[1]?["role"]?.ToString()=="user" &&
               pair.All(m=>m?["images"]==null && m?["content"] is JsonValue)){
                Diagnostics.BadRequest(cause,true);
                RecoveryScope.Current?.Tell("Ollama 400 · опит за генериране на код със същия модел");
                var payload=new {model=input["model"]!.ToString(),system=pair[0]!["content"]!.ToString(),
                    prompt=pair[1]!["content"]!.ToString(),stream=true};
                using var alternate=new HttpRequestMessage(HttpMethod.Post,"api/generate"){Content=JsonContent.Create(payload)};
                var result=await client.SendAsync(alternate,HttpCompletionOption.ResponseHeadersRead,ct);
                if(result.StatusCode!=HttpStatusCode.BadRequest)return result;
                result.Dispose();
                Diagnostics.BadRequest(cause,false);
                throw new ServerFailure(cause,HttpStatusCode.BadRequest);
            }
            Diagnostics.BadRequest(cause,adjustment!="");
            if(adjustment=="")throw new ServerFailure(cause,HttpStatusCode.BadRequest);
            RecoveryScope.Current?.Tell("Ollama 400 · повтарям "+adjustment);
        }
    }
}
