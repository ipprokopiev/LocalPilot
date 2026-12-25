using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using ExcelDataReader;

partial class Pilot {
    const string PlainFormats="txt|md|log|csv|tsv|json|jsonl|xml|yaml|yml|ini|toml|html|css|svg|js|ts|py|cs|sql|java|cpp|h|go|rs|php|rb|sh|ps1";
    static readonly HashSet<string> PlainExtensions=PlainFormats.Split('|').Select(s=>"."+s).ToHashSet(StringComparer.OrdinalIgnoreCase);
    static bool Plain(string ext)=>PlainExtensions.Contains(ext);
    static bool FileInput(string name)=>IsDocument(name)||ScanImage(name)||Plain(Path.GetExtension(name))||name.EndsWith(".zip",StringComparison.OrdinalIgnoreCase);
    static bool FileOutput(string ext)=>Writable(ext)||ext is ".zip" or ".jpg" or ".png" or ".bmp";
    static bool Delimited(string ext)=>ext is ".csv" or ".tsv";
    static bool Prose(string ext)=>ext is ".docx" or ".pdf" or ".pptx" or ".txt" or ".md";
    static string FilePatterns=>string.Join(';',PlainExtensions.Select(x=>"*"+x))+";*.zip";
    static string PlainExt(string format)=>format.ToLowerInvariant() switch{
        "markdown"=>".md","текстов файл"=>".txt","python"=>".py","javascript"=>".js",
        _=>"."+format.ToLowerInvariant()
    };
    static DocPlan? LiteralFile(string ext,string task){
        DocPlan Change(string op,string at,string text)=>new(ext[1..].ToUpperInvariant(),[new(op,at,text)]);
        var m=Regex.Match(task,@"(?is)^(текст|съдържание|данни|код|content|text|добави текст|добави ред|добави накрая|append):[ \t]?(.+)$");
        if(m.Success){
            string value=m.Groups[2].Value;
            if(Delimited(ext)&&value.Contains('|')&&!value.Contains('\t')&&!value.Contains(';')&&m.Groups[1].Value.Equals("данни",StringComparison.OrdinalIgnoreCase))
                return new("Таблица",value.ReplaceLineEndings("\n").Split('\n',StringSplitOptions.RemoveEmptyEntries).Select(line=>new DocChange("row","",line)).ToList());
            return Change(Regex.IsMatch(m.Groups[1].Value,@"(?i)^(добави|append)")?"append":"content","",value);
        }
        m=Regex.Match(task,@"(?is)^(замени|промени|изтрий|вмъкни преди)\s+ред(?:ове)?\s+(\d+(?:-\d+)?)(?:\s*:\s?(.*))?$");
        if(m.Success){
            string op=m.Groups[1].Value.ToLowerInvariant() switch{"изтрий"=>"remove","вмъкни преди"=>"insert",_=>"lines"};
            if(op=="remove"||m.Groups[3].Success)return Change(op,m.Groups[2].Value,m.Groups[3].Value);
        }
        if(Delimited(ext)){
            m=Regex.Match(task,@"(?is)^(?:(?:задай|промени)\s+)?(?:клетка\s+)?([a-z]{1,3}\d+)\s*(?:=|на |:)\s*(.*)$");
            if(m.Success)return Change("cell",m.Groups[1].Value,m.Groups[2].Value);
        }
        return null;
    }
    static string DecodeText(byte[] bytes){
        using var r=new StreamReader(new MemoryStream(bytes),new UTF8Encoding(false,true),true);
        try{
            var value=r.ReadToEnd();
            if(value.Contains('\0'))throw BadChange("Файлът съдържа двоични данни.");
            return value;
        }catch(DecoderFallbackException){throw BadChange("За редакция запази файла като UTF-8 или Unicode с BOM.");}
    }
    static void CheckTextFile(string ext,string text){
        if(text.Length>4_000_000||text.Contains('\0'))throw BadChange("Избери текст с до 4 милиона знака без нулеви байтове.");
        try{
            if(ext==".json")JsonDocument.Parse(text).Dispose();
            if(ext==".jsonl")foreach(var line in text.Split('\n'))if(!string.IsNullOrWhiteSpace(line))JsonDocument.Parse(line).Dispose();
            if(ext is ".xml" or ".svg"){
                using var xml=XmlReader.Create(new StringReader(text),new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null});
                var x=XDocument.Load(xml);
                if(ext==".svg"&&x.Root?.Name.LocalName!="svg")throw BadChange("Липсва коренов елемент svg.");
                if(x.Declaration?.Encoding is string enc&&!enc.Equals("utf-8",StringComparison.OrdinalIgnoreCase))
                    throw BadChange("Задай UTF-8 в XML декларацията.");
            }
        }catch(JsonException e){throw BadChange($"Невалиден JSON на ред {e.LineNumber+1}, позиция {e.BytePositionInLine+1}.");}
        catch(XmlException e){throw BadChange($"Невалиден XML на ред {e.LineNumber}, позиция {e.LinePosition}.");}
    }
    static byte[] WritePlain(string ext,byte[]? source,DocPlan plan){
        string original=source==null?"":DecodeText(source);
        string nl=original.Contains("\r\n")?"\r\n":"\n";
        string text=original;
        if(Delimited(ext)&&plan.changes.Count>1&&plan.changes.All(c=>c.op=="row")){
            var rows=source==null?new List<string[]>():ReadGrid(ext,source);
            rows.AddRange(plan.changes.Select(c=>c.text.Split('|',StringSplitOptions.TrimEntries)));
            text=GridText(rows,ext,Separator(ext,text));
        }else foreach(var c in plan.changes){
            if(text.Length>4_000_000)throw BadChange("Промените надхвърлят 4 милиона знака.");
            string value=c.text.ReplaceLineEndings(nl);
            switch(c.op){
                case "content" when source==null&&plan.changes.Count==1:text=value;break;
                case "append":
                    if(text.Length>0&&!text.EndsWith('\n'))text+=nl;
                    text+=value;break;
                case "replace":
                    string key=c.at.ReplaceLineEndings(nl);
                    if(key.Length==0||!text.Contains(key))throw BadChange("Не намерих точния текст за замяна.");
                    int hits=0;
                    for(int i=0;(i=text.IndexOf(key,i,StringComparison.Ordinal))>=0;i+=key.Length)
                        if(++hits>100000||text.Length+(long)hits*(value.Length-key.Length)>4_000_000)throw BadChange("Твърде голяма замяна.");
                    text=text.Replace(key,value);break;
                case "insert":case "lines":case "remove":{
                    var lines=text.ReplaceLineEndings("\n").Split('\n').ToList();
                    var bounds=c.at.Split('-');
                    int from=PartNumber(bounds[0],lines.Count),to=PartNumber(bounds[^1],lines.Count);
                    if(bounds.Length>2||to<from)throw BadChange("Невалиден диапазон от редове.");
                    if(c.op!="insert")lines.RemoveRange(from,to-from+1);
                    if(c.op!="remove")lines.Insert(from,value);
                    text=string.Join(nl,lines);break;
                }
                case "row" or "cell" when Delimited(ext):{
                    var grid=text.Length==0?new List<string[]>():ReadGrid(ext,Encoding.UTF8.GetBytes(text));
                    if(c.op=="row")grid.Add(c.text.Split('|',StringSplitOptions.TrimEntries));
                    else{
                        if(!Regex.IsMatch(c.at,@"(?i)^[a-z]{1,3}\d{1,6}$"))throw BadChange("Невалиден адрес на клетка.");
                        int col=ColumnNumber(c.at.ToUpperInvariant())-1;
                        int row=PartNumber(Regex.Match(c.at,@"\d+").Value,grid.Count);
                        if(col>=grid[row].Length)throw BadChange("Клетката е извън таблицата.");
                        grid[row][col]=c.text;
                    }
                    text=GridText(grid,ext,Separator(ext,text));break;
                }
                default:throw BadChange("Неподдържана текстова промяна. За редакция посочи точен текст или редове.");
            }
        }
        if(text==original)throw BadChange("Предложението не променя файла.");
        CheckTextFile(ext,text);
        byte[] bytes=Encoding.UTF8.GetBytes(text);
        if(Delimited(ext)){
            var grid=ReadGrid(ext,bytes);
            VerifyGrid(grid);
        }
        if(Delimited(ext)||source!=null&&source.AsSpan().StartsWith(Encoding.UTF8.Preamble))bytes=[..Encoding.UTF8.Preamble,..bytes];
        return bytes;
    }
    static char Separator(string ext,string text){
        if(ext==".tsv")return '\t';
        var line=text.Split('\n',2)[0];
        var plain=Regex.Replace(line,"\"[^\"]*\"","");
        return plain.Contains(';')?';':plain.Contains('\t')?'\t':',';
    }
    static void VerifyGrid(List<string[]> grid){
        if(grid.Count==0||grid.Count>20000||grid.Any(r=>r.Length==0||r.Length!=grid[0].Length)||grid.Sum(r=>(long)r.Length)>100000)
            throw BadChange("Нужна е правоъгълна таблица с до 20 000 реда и 100 000 клетки.");
        foreach(var cell in grid.SelectMany(r=>r))
            if(Regex.IsMatch(cell,@"^\s*[=+@\-]")&&!Regex.IsMatch(cell,@"^\s*[-+]\d+(?:[.,]\d+)?\s*$"))
                throw BadChange("Възможна формула в CSV/TSV. Използвай обикновен текст или Excel за формули.");
    }
    static List<string[]> ReadGrid(string ext,byte[] bytes){
        var rows=new List<string[]>();
        if(ext==".json"){
            using var json=JsonDocument.Parse(bytes.AsMemory(bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble)?3:0));
            if(json.RootElement.ValueKind!=JsonValueKind.Array)throw BadChange("За таблица избери JSON масив от обекти или редове.");
            string[]? keys=null;
            string Cell(JsonElement v)=>v.ValueKind is JsonValueKind.Object or JsonValueKind.Array?
                throw BadChange("Вложени JSON стойности не могат да се запишат като клетка."):v.ToString();
            foreach(var item in json.RootElement.EnumerateArray()){
                if(item.ValueKind==JsonValueKind.Array&&keys==null)rows.Add(item.EnumerateArray().Select(Cell).ToArray());
                else if(item.ValueKind==JsonValueKind.Object&&(keys!=null||rows.Count==0)){
                    if(keys==null){keys=item.EnumerateObject().Select(p=>p.Name).ToArray();rows.Add(keys);}
                    if(item.EnumerateObject().Select(p=>p.Name).Distinct().Count()!=keys.Length||item.EnumerateObject().Count()!=keys.Length)
                        throw BadChange("Нужни са еднакви уникални ключове за всички редове.");
                    rows.Add(keys.Select(k=>item.TryGetProperty(k,out var v)?Cell(v):throw BadChange("Липсва поле "+k)).ToArray());
                }else throw BadChange("Избери еднородни редове в JSON.");
            }
        }else if(Delimited(ext)){
            string text=DecodeText(bytes);
            using var parser=new Microsoft.VisualBasic.FileIO.TextFieldParser(new StringReader(text)){
                TrimWhiteSpace=false,HasFieldsEnclosedInQuotes=true};
            parser.SetDelimiters(Separator(ext,text).ToString());
            try{while(!parser.EndOfData){
                var row=parser.ReadFields();
                if(row!=null)rows.Add(row);
                if(rows.Count>20000)throw BadChange("Прекалено много редове.");
            }}catch(Microsoft.VisualBasic.FileIO.MalformedLineException){throw BadChange("Невалидни кавички в таблицата.");}
        }else{
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            using var stream=new MemoryStream(bytes);
            if(ext==".xlsx"){using var zip=new System.IO.Compression.ZipArchive(stream,System.IO.Compression.ZipArchiveMode.Read,true);DocumentReader.ValidateZip(zip);stream.Position=0;}
            using var reader=ExcelReaderFactory.CreateReader(stream);
            if(reader.ResultsCount!=1||reader.VisibleState!="visible")throw BadChange("Избери файл с един видим лист.");
            while(reader.Read()){
                if((rows.Count+1L)*reader.FieldCount>100000)throw BadChange("Над 100 000 клетки.");
                rows.Add(Enumerable.Range(0,reader.FieldCount).Select(i=>Convert.ToString(reader.GetValue(i),CultureInfo.InvariantCulture)??"").ToArray());
            }
        }
        VerifyGrid(rows);return rows;
    }
    static string GridText(List<string[]> grid,string ext,char? separator=null){
        VerifyGrid(grid);
        char sep=separator??(ext==".tsv"?'\t':',');
        string Escape(string value)=>value.IndexOfAny([sep,'\n','\r','"',';','\t'])>=0?"\""+value.Replace("\"","\"\"")+"\"":value;
        return string.Join("\r\n",grid.Select(r=>string.Join(sep,r.Select(Escape))));
    }
}
