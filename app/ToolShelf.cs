using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

partial class Pilot {
    sealed record ShelfExtension(string Name,string Version,string Description,string Target,string Instructions,bool Enabled);
    sealed record ShelfState(List<ShelfExtension> Extensions,List<string> Favorites,List<string> Recent);
    sealed record ShelfEntry(string Id,string Group,string Title,string Details,string Prefix,bool Enabled=true,ShelfExtension? Extension=null){
        public string SearchText()=>Title+" "+Group+" "+Prefix+" "+Details;
    }
    static string ShelfPath=>Path.Combine(root,"tool-library.json");
    static readonly Dictionary<string,string> ShelfTargets=new(){
        ["Чат"]="",["Canvas"]="/canvas ",["Word"]="/word ",["Excel"]="/excel ",["PDF"]="/pdf ",
        ["PowerPoint"]="/pptx ",["Markdown"]="/md ",["ComfyUI"]="/comfy ",["Екип"]="/team "
    };
    static readonly JsonSerializerOptions ShelfJson=new(){
        WriteIndented=true,AllowDuplicateProperties=false,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
        Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
    static readonly Regex ShelfVariable=new(@"\{\{([\p{L}][\p{L}\d _-]{0,39})\}\}",RegexOptions.CultureInvariant);
    static string[] ShelfFields(string body)=>ShelfVariable.Matches(body).Select(m=>m.Groups[1].Value).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    static void CheckExtension(ShelfExtension ext){
        if(ext==null||string.IsNullOrWhiteSpace(ext.Name)||ext.Name!=ext.Name.Trim()||ext.Name.Length>64||ext.Name.Any(char.IsControl))
            throw BadChange("Въведи име на разширението до 64 знака.");
        if(ext.Version==null||!Regex.IsMatch(ext.Version,@"\A[0-9]{1,5}\.[0-9]{1,5}(?:\.[0-9]{1,5})?\z"))
            throw BadChange("Посочи версия, например 1.0 или 1.2.3.");
        if(ext.Target==null||!ShelfTargets.ContainsKey(ext.Target))throw BadChange("Неподдържан инструмент за разширението.");
        if(ext.Description==null||ext.Description.Length>600||string.IsNullOrWhiteSpace(ext.Instructions)||ext.Instructions.Length>12000||
           (ext.Instructions+ext.Description).Any(c=>char.IsControl(c)&&c is not ('\n' or '\r' or '\t')||char.GetUnicodeCategory(c)==System.Globalization.UnicodeCategory.Format))
            throw BadChange("Въведи инструкции до 12 000 знака и описание до 600 знака без скрити команди.");
        var plain=ShelfVariable.Replace(ext.Instructions,"");
        if(ShelfFields(ext.Instructions).Length>8||plain.Contains("{{")||plain.Contains("}}"))throw BadChange("До 8 полета във формат {{име}}. Започни с буква.");
    }
    static void CheckShelf(ShelfState state){
        if(state==null||state.Extensions==null||state.Favorites==null||state.Recent==null||state.Extensions.Count>100||
           state.Favorites.Count>300||state.Recent.Count>20||state.Favorites.Concat(state.Recent).Any(k=>string.IsNullOrEmpty(k)||k.Length>256))
            throw BadChange("Провери библиотеката. Лимитът е 100 разширения и 300 любими.");
        foreach(var ext in state.Extensions)CheckExtension(ext);
        if(state.Extensions.Select(x=>x.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=state.Extensions.Count)
            throw BadChange("Има разширение с такова име. Избери друго или редактирай съществуващото.");
    }
    static ShelfState ReadShelf(){
        if(!File.Exists(ShelfPath))return new([],[],[]);
        if(Linked(ShelfPath)||new FileInfo(ShelfPath).Length>10000000)throw BadChange("Провери файла tool-library.json.");
        var state=JsonSerializer.Deserialize<ShelfState>(File.ReadAllText(ShelfPath),ShelfJson)??throw BadChange("Невалидна библиотека.");
        CheckShelf(state);return state;
    }
    static void StoreShelf(ShelfState state){
        CheckShelf(state);Directory.CreateDirectory(root);LocalStore.Write(ShelfPath,state);
    }
    static ShelfExtension ReadExtension(string file){
        if(new FileInfo(file).Length>150000)throw BadChange("Избери JSON файл до 150 KB.");
        var ext=JsonSerializer.Deserialize<ShelfExtension>(File.ReadAllText(file),ShelfJson)??throw BadChange("Невалидно разширение.");
        CheckExtension(ext);return ext with{Enabled=false};
    }
    static string ExtensionId(string name)=>"ext/"+name.ToLowerInvariant();
    static string ComposeExtension(ShelfExtension ext,Dictionary<string,string> values,string draft){
        CheckExtension(ext);
        if(!ext.Enabled)throw BadChange("Включи разширението след преглед.");
        var body=ShelfVariable.Replace(ext.Instructions,m=>{
            if(!values.TryGetValue(m.Groups[1].Value,out var v)||string.IsNullOrWhiteSpace(v))throw BadChange("Попълни полето „"+m.Groups[1].Value+"“.");
            return v;
        }).Trim();
        if(!ShelfFields(ext.Instructions).Contains("текст",StringComparer.OrdinalIgnoreCase)&&!string.IsNullOrWhiteSpace(draft))body+="\r\n\r\n"+draft;
        if(ext.Target=="Чат"&&(body.StartsWith('/')||body.StartsWith('$')))throw BadChange("За чат използвай текст вместо команда.");
        string result=ShelfTargets[ext.Target]+body;
        if(result.Length>200000)throw BadChange("Готовият текст е твърде дълъг за чата.");
        return result;
    }
    static List<ShelfEntry> ShelfItems(ShelfState state,Action<string> warning){
        var items=new List<ShelfEntry>();
        void Add(string name,string command,string description)=>items.Add(new("tool/"+command.Trim(),"Инструменти",name,description,command));
        Add("Canvas","/canvas ","Редактирай текст или код до чата.");
        Add("Уеб агент","/web ","Дай задача на вградения браузър.");
        Add("Управление на Windows","/pc ","Избери приложение и опиши действие.");
        Add("Екип за разработка","/exe /studio ","C# с архитект, зависими модули, тестове и контролни точки. Ctrl+Shift+R за таблото.");
        Add("Разпределена работа","/team ","Разпредели текстова задача между няколко Ollama сървъра.");
        Add("Разпознаване на текст","/ocr ","Извлечи текст от снимка или сканиран документ.");
        Add("База знания","/kb ","Задай въпрос за индексираните файлове.");
        Add("Създай приложение","/exe ","Опиши Windows приложението, което искаш да създадеш.");
        foreach(var format in new[]{"Word","Excel","PDF","PowerPoint"})Add("Създай "+format,ShelfTargets[format]+"създай ","Създай документ в "+format+" от описание.");
        foreach(var item in FileCommands)items.Add(new("file/"+item.Group+"/"+item.Prefix.Trim(),"Инструменти",item.Label,item.Group+" · "+item.Prefix.Trim(),item.Prefix));
        void Read(string source,Action read){try{read();}catch(Exception e){warning(source+" · "+e.Message);}}
        Read("Умения",()=>{
            foreach(var s in ReadSkills())items.Add(new("skill/"+s.Name,"Умения",s.Name,s.Description+"\n\n"+s.Keywords+"\n\n"+s.Body,"$"+s.Name+" ",s.Enabled));
        });
        Read("MCP",()=>{
            foreach(var s in ReadMcp())items.Add(new("mcp/"+s.Name,"MCP",s.Name,(s.Stdio?"Локална програма":"Streamable HTTP")+"\n"+s.Address+"\n\nИзпрати командата за списък с инструменти или добави ? и задача за избор от Ollama.","/mcp "+s.Name+" ",s.Enabled));
        });
        Read("Демонстрации",()=>{
            foreach(var r in ReadDemos())items.Add(new("demo/"+r.Name,"Демонстрации",r.Name,Path.GetFileName(r.Program)+"\n\n"+string.Join("\n",r.Steps.Select((s,i)=>(i+1)+". "+s)),"/demo "+r.Name));
        });
        foreach(var e in state.Extensions)items.Add(new(ExtensionId(e.Name),"Разширения",e.Name,e.Target+" · v"+e.Version+"\n\n"+e.Description+"\n\n"+e.Instructions,ShelfTargets[e.Target],e.Enabled,e));
        return items;
    }
    static IEnumerable<ShelfEntry> ShelfFind(List<ShelfEntry> items,ShelfState state,string group,string query){
        var words=query.Split(' ',StringSplitOptions.RemoveEmptyEntries);
        return items.Where(x=>group switch{"Всички"=>true,"Любими"=>state.Favorites.Contains(x.Id),"Последни"=>state.Recent.Contains(x.Id),_=>x.Group==group})
            .Where(x=>words.All(w=>x.SearchText().Contains(w,StringComparison.OrdinalIgnoreCase)))
            .OrderBy(x=>group=="Последни"?state.Recent.IndexOf(x.Id):state.Favorites.Contains(x.Id)?0:1)
            .ThenByDescending(x=>x.Title.StartsWith(query,StringComparison.OrdinalIgnoreCase)).ThenBy(x=>x.Title);
    }
}
