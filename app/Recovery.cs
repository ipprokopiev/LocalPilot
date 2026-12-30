using System.Net;
using System.Net.Http.Json;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;

partial class Pilot {
    sealed partial class Diagnostics {
        [StructLayout(LayoutKind.Sequential)]
        struct Memory {
            public uint Length,Load;
            public ulong Total,Available,Page,FreePage,Virtual,FreeVirtual,Extended;
        }
        [DllImport("kernel32.dll")]
        static extern bool GlobalMemoryStatusEx(ref Memory stats);
        internal static void Ram(){
            var m=new Memory{Length=(uint)Marshal.SizeOf<Memory>()};
            if(GlobalMemoryStatusEx(ref m))
                Event($"memory usedMiB={(m.Total-m.Available)>>20} availableMiB={m.Available>>20} processMiB={Environment.WorkingSet>>20}");
        }
        internal static void Server(string cause,string health,bool retry){
            Event($"ollama.500 cause={cause} health={health} retry={retry}");
            Ram();
        }
    }

    sealed class RecoveryScope(Profile[] choices,Job job,Action<string> notify,Func<Capacity>? resources=null):IDisposable {
        static readonly AsyncLocal<RecoveryScope?> slot=new();
        readonly RecoveryScope? before=slot.Value;
        readonly HashSet<string> failed=new(StringComparer.OrdinalIgnoreCase);
        HashSet<string>? available;
        public static RecoveryScope? Current=>slot.Value;
        public RecoveryScope Activate(){slot.Value=this;return this;}
        public void Dispose()=>slot.Value=before;
        public void Tell(string text)=>notify(text);
        public void Configure(JsonObject body){
            if(!OnLan&&choices.Length>0&&resources!=null)resources().Configure(body,Environment.ProcessorCount);
        }
        public string Fit(string id,bool images){
            if(OnLan||resources==null||choices.FirstOrDefault(x=>x.Id==id) is not {} p)return id;
            var load=resources();
            var selected=load.Choose(p,choices.Where(x=>!failed.Contains(x.Id)&&(available==null||available.Contains(x.Id))),images?Job.Vision:job);
            Diagnostics.ResourceChoice(load.Load,selected!=p,load.Threads(Environment.ProcessorCount));
            if(selected!=p)Tell($"AUTO · ограничена памет · {id} → {selected.Id}");
            return selected.Id;
        }
        public string? Next(string id,bool images,HashSet<string>? installed=null){
            if(installed!=null)available=installed;
            var original=choices.FirstOrDefault(p=>p.Id==id);
            if(original==null||!failed.Contains(id))return null;
            var role=images?Job.Vision:job;
            return choices.Where(p=>p.Fits(role)&&!failed.Contains(p.Id)&&(available==null||available.Contains(p.Id)))
                .OrderByDescending(p=>p.Score(role)).Select(p=>p.Id).FirstOrDefault();
        }
        public void Failed(string id){
            failed.Add(id);
            var digest=choices.FirstOrDefault(p=>p.Id==id)?.Digest;
            if(!string.IsNullOrEmpty(digest))
                foreach(var p in choices.Where(p=>p.Digest==digest))failed.Add(p.Id);
        }
    }
    sealed class ServerFailure(string cause,HttpStatusCode status=HttpStatusCode.InternalServerError):HttpRequestException(
        status==HttpStatusCode.BadRequest?"Ollama HTTP 400 · "+(cause switch{
            "context"=>"Контекстът е твърде малък. Увеличи контекста в Ollama или избери модел с по-голям контекст.",
            "image"=>"Моделът отказа изображението. Избери модел със зрение.",
            "format"=>"Сървърът отказа формата на отговора. Избери друг модел или обнови Ollama.",
            "model"=>"Избери модел за чат и програмиране.",
            _=>"Сървърът отказа заявката. Провери модела и версията на Ollama."
        }):"Ollama HTTP 500 • "+cause,null,status){
        public string Cause=>cause;
    }
    static async Task CheckOllama(HttpResponseMessage response,CancellationToken ct){
        if(response.StatusCode==HttpStatusCode.InternalServerError){
            string reason="unknown";
            try{
                using var limit=CancellationTokenSource.CreateLinkedTokenSource(ct);
                limit.CancelAfter(3000);
                using var reader=new StreamReader(await response.Content.ReadAsStreamAsync(limit.Token));
                char[] buffer=new char[4096];
                var s=new string(buffer,0,await reader.ReadBlockAsync(buffer.AsMemory(),limit.Token)).ToLowerInvariant();
                bool Has(params string[] words)=>words.Any(s.Contains);
                reason=Has("out of memory","requires more","insufficient memory","cannot allocate","not enough memory","cuda malloc","unable to allocate","failed to allocate","not enough system memory","requires more system memory","allocation failed")?"memory":
                    Has("context length","context size")?"context":
                    Has("cuda","vulkan","gpu","rocm")?"gpu":
                    Has("runner","exit status")?"runner":
                    Has("load model","loading model","model load")?"load":"unknown";
            }catch(Exception e)when(e is IOException or OperationCanceledException or HttpRequestException){ct.ThrowIfCancellationRequested();}
            throw new ServerFailure(reason);
        }
        response.EnsureSuccessStatusCode();
    }
    static async Task<string> Ask(string name,List<object> messages,bool tools,CancellationToken ct,Action<string>? stream=null,JsonNode? schema=null,bool repair=false,bool generatingCode=false){
        var scope=RecoveryScope.Current;
        bool images=scope!=null&&messages.Any(m=>m is JsonObject node?node.ContainsKey("images"):m is IDictionary<string,object> dict?dict.ContainsKey("images"):m.GetType().GetProperty("images")!=null);
        int reconnect=0;
        bool started=false;
        Action<string>? forward=stream==null?null:chunk=>{started|=chunk.Length>0;stream(chunk);};
        string current=scope?.Next(name,images)??name;
        while(true){
            ct.ThrowIfCancellationRequested();
            if(scope!=null)current=scope.Fit(current,images);
            try{return await AskOnce(current,messages,tools,ct,forward,schema?.DeepClone(),repair,generatingCode);}
            catch(Exception e)when(!ct.IsCancellationRequested&&!started&&reconnect<2&&
                e is HttpRequestException{StatusCode:null} or EndOfStreamException or System.Net.Http.HttpIOException or TaskCanceledException){
                reconnect++;scope?.Tell($"Възстановявам връзката с Ollama · {reconnect}/2");
                await Task.Delay(reconnect*1500,ct);
            }
            catch(ServerFailure failure){
                scope?.Failed(current);
                string health="unavailable";
                string? next=null;
                using var limit=CancellationTokenSource.CreateLinkedTokenSource(ct);
                limit.CancelAfter(4000);
                try{
                    var tags=await api.GetFromJsonAsync<JsonObject>("api/tags",limit.Token);
                    if(tags?["models"] is JsonArray models){
                        health="ready";
                        var installed=models.Select(m=>m?["name"]?.ToString()??"").ToHashSet(StringComparer.OrdinalIgnoreCase);
                        next=scope?.Next(current,images,installed);
                    }else health="invalid";
                }catch(Exception e)when(e is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException or IOException or InvalidOperationException){
                    ct.ThrowIfCancellationRequested();
                }
                if(failure.StatusCode==HttpStatusCode.InternalServerError)Diagnostics.Server(failure.Cause,health,next!=null);
                if(next==null)throw;
                scope!.Tell($"Ollama {(int)failure.StatusCode!} ({failure.Cause}) · {current} → {next}");
                current=next;
            }
        }
    }
}
