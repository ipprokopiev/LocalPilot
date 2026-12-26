using System.Drawing.Imaging;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

partial class Pilot {
    sealed record ComfyOptions(bool Enabled=false,int Port=8188,string Model="",int Width=768,int Height=768,int Steps=24,int Strength=55,string Negative="",long Seed=-1){
        public bool Valid=>Port is >=1 and <=65535&&Width is >=256 and <=1536&&Height is >=256 and <=1536&&Width%8==0&&Height%8==0&&Steps is >=1 and <=80&&Strength is >=1 and <=100&&Seed is >=-1 and <=2147483647&&Negative is {Length:<=1000}&&Model is {Length:<=1024};
    }
    static HttpClient ComfyApi(int port)=>new(new HttpClientHandler{AllowAutoRedirect=false,UseProxy=false,UseCookies=false}){
        BaseAddress=new Uri($"http://127.0.0.1:{port}/"),Timeout=TimeSpan.FromSeconds(30),MaxResponseContentBufferSize=24*1024*1024
    };
    static async Task<JsonNode> ComfyJson(HttpResponseMessage response,CancellationToken ct){
        using(response){
            if(!response.IsSuccessStatusCode)throw BadChange($"ComfyUI • HTTP {(int)response.StatusCode}. Провери порта, модела и дали са налични стандартните възли.");
            return await response.Content.ReadFromJsonAsync<JsonNode>(ct)??throw BadChange("Празен отговор от ComfyUI.");
        }
    }
    static async Task<string[]> ComfyModels(HttpClient api,CancellationToken ct){
        var info=await ComfyJson(await api.GetAsync("object_info/CheckpointLoaderSimple",ct),ct);
        if(info["CheckpointLoaderSimple"]?["input"]?["required"]?["ckpt_name"]?[0] is not JsonArray names)
            throw BadChange("Сървърът не върна списък на моделите за CheckpointLoaderSimple.");
        var models=names.Select(n=>n?.ToString()??"").Where(n=>n.Length is >0 and <=1024&&!n.Any(char.IsControl)).Distinct().Order().ToArray();
        if(models.Length==0)throw BadChange("Няма модели. Добави съвместим SD 1.5 или SDXL checkpoint в ComfyUI/models/checkpoints и обнови списъка.");
        return models;
    }
    static object ComfyGraph(ComfyOptions o,string description,string? uploaded,long seed){
        object Node(string type,object inputs)=>new{class_type=type,inputs};
        object[] Link(int id,int slot=0)=>[id.ToString(),slot];
        var nodes=new Dictionary<string,object>{
            ["1"]=Node("CheckpointLoaderSimple",new{ckpt_name=o.Model}),
            ["2"]=Node("CLIPTextEncode",new{text=description,clip=Link(1,1)}),
            ["3"]=Node("CLIPTextEncode",new{text=o.Negative,clip=Link(1,1)}),
            ["4"]=uploaded==null?Node("EmptyLatentImage",new{width=o.Width,height=o.Height,batch_size=1}):Node("VAEEncode",new{pixels=Link(8),vae=Link(1,2)}),
            ["5"]=Node("KSampler",new{seed,steps=o.Steps,cfg=7.0,sampler_name="euler",scheduler="normal",denoise=uploaded==null?1.0:o.Strength/100d,model=Link(1),positive=Link(2),negative=Link(3),latent_image=Link(4)}),
            ["6"]=Node("VAEDecode",new{samples=Link(5),vae=Link(1,2)}),
            ["7"]=Node("SaveImage",new{images=Link(6),filename_prefix="LocalPilot"})
        };
        if(uploaded!=null)nodes["8"]=Node("LoadImage",new{image=uploaded});
        return nodes;
    }
    static byte[] ComfyPng(byte[] raw,bool input){
        using var buffer=new MemoryStream(raw);
        using var img=Image.FromStream(buffer,false,true);
        if((long)img.Width*img.Height>32000000||img.Width<8||img.Height<8)throw BadChange("Неподходящ размер на изображението.");
        double scale=input?Math.Min(1,1536d/Math.Max(img.Width,img.Height)):1;
        int Size(int n)=>input?Math.Max(8,(int)Math.Round(n*scale/8)*8):n;
        using var copy=new Bitmap(img,Size(img.Width),Size(img.Height));
        using var png=new MemoryStream();copy.Save(png,ImageFormat.Png);
        if(png.Length>8000000)throw BadChange("Изображението е над 8 MB. Избери по-малък размер.");
        return png.ToArray();
    }
    static async Task<byte[]> ComfyRun(HttpClient api,ComfyOptions o,string prompt,string? photo,long seed,Action<string> progress,CancellationToken ct){
        if(!o.Enabled||!o.Valid||string.IsNullOrWhiteSpace(o.Model))throw BadChange("Провери настройките на ComfyUI и избери модел.");
        if(string.IsNullOrWhiteSpace(prompt)||prompt.Length>4000)throw BadChange("Опиши изображението с до 4000 знака.");
        progress("Проверявам модела");
        if(!(await ComfyModels(api,ct)).Contains(o.Model))throw BadChange("Избраният модел липсва. Обнови списъка в Настройки → ComfyUI.");
        string? uploaded=null;
        if(photo!=null){
            progress("Подготвям копие на снимката");
            var bytes=await Task.Run(()=>ComfyPng(Convert.FromBase64String(photo),true),ct);
            string file="LP-"+Guid.NewGuid().ToString("N")+".png";
            using var form=new MultipartFormDataContent();
            var content=new ByteArrayContent(bytes);
            content.Headers.ContentType=new("image/png");
            form.Add(content,"image",file);form.Add(new StringContent("input"),"type");
            var upload=await ComfyJson(await api.PostAsync("upload/image",form,ct),ct);
            if(upload["name"]?.ToString()!=file||!string.IsNullOrEmpty(upload["subfolder"]?.ToString()))throw BadChange("ComfyUI не потвърди получената снимка.");
            uploaded=file;
        }
        progress("Подавам задача");
        var job=await ComfyJson(await api.PostAsJsonAsync("prompt",new{prompt=ComfyGraph(o,prompt,uploaded,seed),client_id=Guid.NewGuid().ToString("N")},ct),ct);
        string id=job["prompt_id"]?.ToString()??"";
        if(!Regex.IsMatch(id,@"\A[a-zA-Z0-9_-]{1,128}\z"))throw BadChange("ComfyUI не прие задачата. Провери съвместимостта на модела.");
        try{
            progress(photo==null?"Генерирам изображение":"Редактирам изображение");
            while(true){
                var history=await ComfyJson(await api.GetAsync("history/"+id,ct),ct);
                if(history[id] is not {} entry){await Task.Delay(1000,ct);continue;}
                if(entry["status"]?["status_str"]?.ToString() is "error" or "interrupted")
                    throw BadChange("ComfyUI прекъсна задачата. Провери модела, свободната VRAM и журнала на сървъра.");
                if(entry["outputs"]?["7"]?["images"] is not JsonArray {Count:>0} pictures||pictures[0] is not {} image)
                    throw BadChange("Задачата завърши без изображение.");
                string file=image["filename"]?.ToString()??"";
                if(image["type"]?.ToString()!="output"||!file.StartsWith("LocalPilot",StringComparison.Ordinal)||!file.EndsWith(".png",StringComparison.OrdinalIgnoreCase)||file.IndexOfAny(Path.GetInvalidFileNameChars())>=0||!string.IsNullOrEmpty(image["subfolder"]?.ToString()))
                    throw BadChange("Неочакван изходен файл от ComfyUI.");
                progress("Проверявам готовата снимка");
                var raw=await api.GetByteArrayAsync("view?type=output&filename="+Uri.EscapeDataString(file),ct);
                return await Task.Run(()=>ComfyPng(raw,false),ct);
            }
        }catch(OperationCanceledException) when(ct.IsCancellationRequested){
            // Remove this pending job only. Legacy /interrupt can stop another user's work.
            using var limit=new CancellationTokenSource(1500);
            try{using var removed=await api.PostAsJsonAsync("queue",new{delete=new[]{id}},limit.Token);}catch(Exception){}
            throw;
        }
    }
}
