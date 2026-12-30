using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

partial class Pilot {
    record ModelOffer(string Id,string Size,string Purpose);
    static readonly ModelOffer[] offers=[
        new("embeddinggemma:latest","0,62 GB","Семантично търсене в базата знания"),
        new("qwen3.5:4b","3,3–4 GB","Чат, документи, снимки и инструменти"),
        new("qwen2.5-coder:7b","4,7 GB","Програмиране и поправки в код"),
        new("llama3.2:3b","2 GB","Разговори, превод и обобщаване"),
        new("gemma3:4b","3,4 GB","Текст и анализ на снимки"),
        new("deepseek-r1:8b","5,2 GB","Логика и задачи с разсъждение"),
        new("qwen3.5:0.8b","1,2–1,3 GB","Лек модел за текст и изображения"),
        new("qwen3.5:2b","2,7–3,1 GB","Текст, снимки и инструменти"),
        new("qwen3.5:9b","6,6–7,6 GB","Сложни задачи, код и снимки"),
        new("qwen2.5-coder:1.5b","986 MB","Кратки примери с код"),
        new("qwen2.5-coder:3b","1,9 GB","Програмиране и анализ на код"),
        new("qwen2.5-coder:14b","9 GB","Програмиране и проверка на код"),
        new("llama3.2:1b","1,3 GB","Кратки въпроси и текст"),
        new("gemma3:1b","806 MB","Лек модел за текст"),
        new("gemma3:12b","8,2 GB","Анализ на снимки и документи"),
        new("deepseek-r1:1.5b","1,1 GB","Логически задачи"),
        new("deepseek-r1:14b","9 GB","Разсъждение и анализ"),
        new("gpt-oss:20b","14 GB","Сложни задачи и инструменти"),
        new("smollm2:135m","271 MB","Малък модел за проби с текст")
    ];
    static string? LibraryId(string input){
        var id=input.Trim().ToLowerInvariant();
        if(id.Length>150||id.Contains("cloud")||id.Contains("..")||
           !Regex.IsMatch(id,@"\A(?:[a-z0-9][a-z0-9_-]*/)?[a-z0-9][a-z0-9._-]*(?::[a-z0-9][a-z0-9._-]*)?\z"))return null;
        return id.Contains(':')?id:id+":latest";
    }
    static string ModelBytes(long bytes)=>bytes>=1000000000?$"{bytes/1e9:0.##} GB":$"{bytes/1e6:0.#} MB";
    static string OllamaFailure(string? error)=>error switch{
        null or ""=>"Ollama не успя да изпълни заявката.",
        _ when error.Contains("file does not exist")||error.Contains("not found")=>"Моделът не е намерен. Провери името и версията.",
        _ when error.Contains("no space")||error.Contains("not enough space")=>"Няма достатъчно място на диска за този модел.",
        _=>Clip(error,250)
    };
    static async Task TransferModel(string id,bool remove,Action<string,int> progress,CancellationToken ct){
        if(!remove&&LibraryId(id)==null)throw new InvalidDataException("Избери локален модел от библиотеката на Ollama.");
        using var request=new HttpRequestMessage(remove?HttpMethod.Delete:HttpMethod.Post,remove?"api/delete":"api/pull"){
            Content=remove?JsonContent.Create(new{model=id}):JsonContent.Create(new{model=id,stream=true})
        };
        using var response=await api.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,ct);
        if(!response.IsSuccessStatusCode){
            string error=await response.Content.ReadAsStringAsync(ct);
            try{error=JsonNode.Parse(error)?["error"]?.ToString()??error;}catch(System.Text.Json.JsonException){}
            throw new InvalidDataException(OllamaFailure(error));
        }
        if(remove)return;
        using var stream=await response.Content.ReadAsStreamAsync(ct);
        using var reader=new StreamReader(stream);
        using var idle=CancellationTokenSource.CreateLinkedTokenSource(ct);
        while(true){
            idle.CancelAfter(TimeSpan.FromMinutes(3));
            string? line=await reader.ReadLineAsync(idle.Token);
            if(line==null)throw new IOException("Връзката прекъсна преди края на изтеглянето. Опитай отново.");
            if(string.IsNullOrWhiteSpace(line))continue;
            var part=JsonNode.Parse(line);
            if(part?["error"] is {} error)throw new InvalidDataException(OllamaFailure(error.ToString()));
            var phase=part?["status"]?.ToString();
            if(phase=="success")return;
            if(long.TryParse(part?["total"]?.ToString(),out var total)&&total>0){
                long.TryParse(part?["completed"]?.ToString(),out var done);
                int percent=(int)Math.Clamp(100d*done/total,0,100);
                progress($"Изтеглям част · {ModelBytes(done)} от {ModelBytes(total)} · {percent}%",percent);
            }else progress(phase switch{
                "pulling manifest"=>"Проверявам версията…","verifying sha256 digest"=>"Проверявам изтеглените данни…",
                "writing manifest" or "removing any unused layers"=>"Завършвам инсталацията…",_=>"Изтеглям модела…"
            },-1);
        }
    }
    static string ModelSkills(Profile p){
        if(p.Id.StartsWith("translategemma:",StringComparison.OrdinalIgnoreCase))return "Превод на текст";
        var labels=new List<string>();
        if(p.SD)return "Генериране на снимки · управлява се от Stable Diffusion";
        if(p.Code)labels.Add("Програмиране");
        if(p.Text&&!p.Code)labels.Add("Чат и документи");
        if(p.Caps.Contains("thinking"))labels.Add("Разсъждение");
        if(p.Caps.Contains("tools"))labels.Add("Инструменти");
        if(p.Fits(Job.Vision))labels.Add("Снимки");
        if(p.Caps.Contains("embedding"))labels.Add("Векторно представяне на текст");
        return labels.Count==0?"Няма данни за съвместими задачи":string.Join("  ·  ",labels);
    }
}
