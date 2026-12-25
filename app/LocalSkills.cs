using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

partial class Pilot {
    record LocalSkill(string Name,string Description,string Keywords,string Body,bool Enabled=true);
    static string SkillFile=>Path.Combine(root,"skills.json");
    static readonly AsyncLocal<LocalSkill?> currentSkill=new();
    static void CheckSkill(LocalSkill s){
        if(!Regex.IsMatch(s.Name,@"\A[\p{L}][\p{L}0-9_-]{0,62}\z"))
            throw new InvalidDataException("Започни името с буква. Допускат се до 63 знака с букви, цифри, тире или долна черта.");
        if(string.IsNullOrWhiteSpace(s.Body)||s.Body.Length>16000||s.Body.Contains('\0'))
            throw new InvalidDataException("Въведи текстови инструкции до 16 000 знака.");
        if(s.Description.Length>1500||s.Keywords.Length>300)throw new InvalidDataException("Съкрати описанието или ключовите думи.");
    }
    static List<LocalSkill> ReadSkills(){
        if(!File.Exists(SkillFile))return [];
        var items=JsonSerializer.Deserialize<List<LocalSkill>>(File.ReadAllText(SkillFile))??throw new InvalidDataException("Невалиден списък с умения.");
        foreach(var s in items)CheckSkill(s);
        return items;
    }
    static void StoreSkills(List<LocalSkill> items){
        foreach(var s in items)CheckSkill(s);
        if(items.Select(s=>s.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=items.Count)
            throw new InvalidDataException("Вече има умение с това име.");
        Directory.CreateDirectory(root);
        File.WriteAllText(SkillFile+".tmp",JsonSerializer.Serialize(items));
        File.Move(SkillFile+".tmp",SkillFile,true);
    }
    static LocalSkill ImportSkill(string file){
        static string Read(Stream stream){
            using var reader=new StreamReader(stream,new UTF8Encoding(false,true));
            var buffer=new char[24001];
            int n=reader.ReadBlock(buffer,0,buffer.Length);
            if(n>=buffer.Length)throw new InvalidDataException("Файлът е твърде дълъг. Съкрати инструкциите.");
            return new string(buffer,0,n);
        }
        using var source=File.OpenRead(file);
        if(source.Length>25*MiB)throw new InvalidDataException("Избери файл до 25 MB.");
        string raw;
        if(Path.GetExtension(file).Equals(".zip",StringComparison.OrdinalIgnoreCase)){
            using var archive=new ZipArchive(source,ZipArchiveMode.Read);
            var entries=archive.Entries.Where(e=>e.Name.Equals("SKILL.md",StringComparison.OrdinalIgnoreCase)&&!e.FullName.StartsWith("__MACOSX/")).ToArray();
            if(entries.Length!=1)throw new InvalidDataException("Архивът трябва да съдържа точно един SKILL.md.");
            using var stream=entries[0].Open();raw=Read(stream);
        }else raw=Read(source);
        raw=raw.ReplaceLineEndings("\n").Trim();
        string name=Path.GetFileNameWithoutExtension(file).Replace(' ','-'),description="",keywords="";
        if(raw.StartsWith("---\n")){
            var end=Regex.Match(raw[4..],@"(?m)^---[ \t]*$");
            if(!end.Success)throw new InvalidDataException("Липсва край на заглавната част в SKILL.md.");
            var meta=raw.Substring(4,end.Index);
            string Field(string key){
                var value=Regex.Match(meta,@"(?m)^"+key+@":[ \t]*(.*)$").Groups[1].Value.Trim();
                if(value is "|" or ">" or "|-" or ">-")
                    value=string.Join(" ",meta.Split('\n').SkipWhile(l=>!l.StartsWith(key+":")).Skip(1).TakeWhile(l=>l.StartsWith(' ')||l.StartsWith('\t')).Select(l=>l.Trim()));
                return value.Trim('\'','"');
            }
            name=Field("name");description=Field("description");keywords=Field("keywords");
            raw=raw[(4+end.Index+end.Length)..].Trim();
        }
        return new(name,description,keywords,raw);
    }
    static (LocalSkill? Skill,string Task) ResolveSkill(IEnumerable<LocalSkill> items,string text){
        var match=Regex.Match(text,@"(?i)^\s*(?:/skill\s+|\$(?=[\p{L}]))([\p{L}0-9_-]+)(?:\s+|$)");
        if(match.Success){
            var chosen=items.FirstOrDefault(s=>s.Enabled&&s.Name.Equals(match.Groups[1].Value,StringComparison.OrdinalIgnoreCase));
            if(chosen==null)throw new InvalidDataException("Умението липсва или е изключено. Виж „Настройки → Умения“.");
            return (chosen,text[match.Length..].Trim());
        }
        var best=items.Where(s=>s.Enabled).SelectMany(s=>s.Keywords.Split([',',';'],StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)
            .Select(k=>(s,k))).Where(x=>Regex.IsMatch(text,@"(?<![\p{L}\d])"+Regex.Escape(x.k)+@"(?![\p{L}\d])",RegexOptions.IgnoreCase))
            .OrderByDescending(x=>x.k.Length).FirstOrDefault();
        return (best.s,text);
    }
    static void IncludeSkill(JsonObject body,bool tools){
        if(tools||currentSkill.Value is not {} skill||body["messages"] is not JsonArray messages)return;
        var prompt=messages.LastOrDefault(m=>m?["role"]?.ToString()=="user");
        if(prompt?["content"] is not JsonValue content||!content.TryGetValue<string>(out var text))return;
        prompt["content"]=text+"\n\nСледвай тези инструкции за отговора:\n"+skill.Body;
        if(body["format"]==null)body["options"]=new JsonObject{["temperature"]=0.15};
    }
}
