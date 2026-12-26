using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

partial class Pilot {
    static readonly (string Group,string Label,string Prefix)[] FileCommands=[
        ("Excel","Финансов отчет","/excel финансов отчет:\r\nПериод|Приходи|Разходи\r\n"),
        ("Excel","Колонна графика","/excel добави колонна графика "),("Excel","Линейна графика","/excel добави линейна графика "),
        ("Excel","Кръгова диаграма","/excel добави кръгова диаграма "),("Excel","Задай формула в клетка","/excel задай "),
        ("Текст и данни","Текстов файл","/txt "),("Текст и данни","Markdown","/md "),("Текст и данни","CSV таблица","/csv "),
        ("Текст и данни","JSON","/json "),("Текст и данни","XML","/xml "),("Текст и данни","Редактирай прикачения файл","/doc "),
        ("Текст и данни","Диаграма от таблица","/chart"),("Текст и данни","Сравни два текста","/diff"),("Текст и данни","Преобразувай формат","/convert "),
        ..new[]{"PDF","DOCX","XLSX","CSV","TSV","JSON","TXT","MD","PNG","JPG","BMP"}.Select(x=>("Преобразувай","Запази като "+x,"/convert "+x.ToLowerInvariant())),
        ("Снимки","ComfyUI · Създай изображение","/comfy "),("Снимки","ComfyUI · Редактирай снимка","/img2img "),
        ("Снимки","Преоразмери • ширина x височина","/resize "),("Снимки","Изрежи • X Y ширина височина","/crop "),
        ("Снимки","Завърти • 90, 180 или 270°","/rotate "),("Снимки","Снимки в PDF","/convert pdf"),
        ("PDF и ZIP","Обедини PDF файлове","/merge"),("PDF и ZIP","Извлечи PDF страници","/pages "),
        ("PDF и ZIP","Създай ZIP архив","/zip"),("PDF и ZIP","Извлечи файл по име","/unzip "),
        ("Помощ","Всички файлови команди","/files"),
        ..PlainFormats.Split('|').Where(x=>x is not ("txt" or "md" or "csv" or "json" or "xml")).Select(x=>("Код и други формати","Файл ."+x,"/"+x+" "))
    ];
    void UseFileCommand(string prefix){
        if(active!=null)return;
        if(prefix=="/files"){Say("LocalPilot",FileHelp);return;}
        input.Text=prefix+(input.TextLength>0&&!prefix.EndsWith(' ')?" ":"")+input.Text;
        input.SelectionStart=input.TextLength;input.Focus();
    }
    const string FileHelp="""
        **ComfyUI · снимки**
        В Настройки → По задача → ComfyUI избери локален модел. Напиши /comfy с описание за ново изображение. За промяна прикачи снимка или избери „Редактирай“ под готовия файл и напиши /img2img с описание на желания резултат.

        **Excel · формули и графики**
        В меню „Excel“ избери „Финансов отчет“ и допиши периодите на отделни редове, например Януари|1200|850. Използвай една валута за всички суми.
        За отворена таблица напиши „Задай D2 = ROUND(B2*C2,2)“ или „Добави линейна графика A1:C5 Продажби“. Първият ред съдържа заглавия, а първата колона задава категориите.

        **Задачи с няколко стъпки**
        Прикачи таблица и напиши „Преобразувай в XLSX и TSV“. За поредни операции използвай „после“ или започни нов ред с -> пред следващата команда.
        Под готовия файл избери „Преглед“ или „Версии“. От меню „Режим на агента“ управляваш записването на копия.
        **Създаване и редакция**
        /word, /excel, /pptx, /pdf или /txt и описание на задачата.
        /txt текст: Здравей • /doc замени ред 1: Нов текст • /doc добави накрая: Край
        /csv данни: Име|Цена (следващите редове въведи с Shift+Enter) • /doc B2=15
        /chart създава PNG диаграма от таблица с две колони (име и стойност) и заглавен ред. /diff сравнява два текста по номера на редове.
        **След прикачване**
        /convert csv, tsv, xlsx, docx или json за таблица с един лист. /convert txt, md, docx или pdf за текст без оформлението.
        /merge обединява PDF по ред на прикачване. /pages 1-3,5 извлича страници.
        /resize 800x600 запазва пропорциите. /crop 0 0 300 200 изрязва от горния ляв ъгъл. /rotate 90 завърта надясно. /convert png, jpg, bmp или pdf за снимки.
        /zip архивира до 5 файла с общ размер до 25 MB. /unzip име.txt извлича един файл.
        **Текстови формати и код** • напиши / пред разширението и опиши задачата или използвай „код:“ за дословен текст.
        """+"\n"+PlainFormats;
    static WriteIntent? ToolIntent(string q){
        var m=Regex.Match(q.Trim(),@"(?i)^(?:/(zip|unzip|merge|pages|convert|resize|rotate|crop|diff|chart)|(?:архивирай|създай zip)(?: файловете)?|направи диаграма|обедини pdf(?: файловете)?|извлечи страници|преоразмери(?: снимката)?|завърти снимката(?: на)?|изрежи снимката|(?:конвертирай|преобразувай)(?: файла| снимката| таблицата| документа)? в)(?:\s+(.+))?$");
        if(!m.Success)return null;
        string op=m.Groups[1].Value.ToLowerInvariant();
        if(op=="")op=q.Trim().ToLowerInvariant().Split(' ')[0] switch{
            "направи"=>"chart","архивирай" or "създай"=>"zip","обедини"=>"merge","извлечи"=>"pages","преоразмери"=>"resize","завърти"=>"rotate","изрежи"=>"crop",_=>"convert"};
        string arg=m.Groups[2].Value.Trim();
        string ext=op switch{
            "zip"=>".zip","unzip"=>Path.GetExtension(arg).ToLowerInvariant(),"merge" or "pages"=>".pdf","diff"=>".txt",
            "convert"=>arg.ToLowerInvariant().TrimStart('.') switch{"jpeg"=>".jpg","word"=>".docx","excel"=>".xlsx",var f=>"."+f},
            _=>".png"};
        return new(ext,op,false,new("Файлове",[new("tool",op,arg)]));
    }
    async Task ProcessFiles(string ext,string question,DocChange tool,CancellationToken ct){
        if(documents.Count==0)throw BadChange("Прикачи файл преди командата. Виж /files за примери.");
        if(!FileOutput(ext))throw BadChange("Посочи поддържан формат или пълно име при /unzip. Виж /files.");
        var files=new List<FilePart>();
        long total=0;
        foreach(var d in documents){
            byte[] data;
            if(d.Pixels!=null)data=d.Pixels;
            else{
                await using var stream=File.OpenRead(d.FileName);
                if(stream.Length+total>FileLimit)throw BadChange("Избери общо до 25 MB.");
                data=new byte[stream.Length];await stream.ReadExactlyAsync(data,ct);
            }
            total+=data.Length;
            files.Add(new(d.Name,data));
        }
        string title=tool.at switch{"zip"=>"Архив","merge"=>"Обединен PDF","pages"=>"Страници","diff"=>"Сравнение","chart"=>"Диаграма","unzip"=>Path.GetFileNameWithoutExtension(tool.text),_=>Path.GetFileNameWithoutExtension(files[0].Name)};
        var plan=new DocPlan(title,[tool]);
        status.Text="Обработвам файловете локално…";
        using var job=new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(new WriteJob(null,plan,"",files.ToArray())));
        var result=await RunDocumentWorker(job,ext,true,ct);
        string details=string.Join("\r\n",files.Select(f=>f.Name))+$"\r\n→ {ext} • {result.Output!.Length:N0} B";
        if(tool.at=="convert"&&!files.All(x=>ScanImage(x.Name)))details+="\r\nТекстовият експорт губи оформлението. Таблиците пренасят стойности без формули и стилове.";
        if(ext is ".jpg" or ".png" or ".bmp"&&tool.at!="unzip"){
            using var imageData=new MemoryStream(result.Output);
            using var image=Image.FromStream(imageData);
            details+=$" • {image.Width} × {image.Height} px";
        }
        if(tool.at=="unzip")details+="\r\nПровери произхода преди отваряне.";
        if(ext is ".txt" or ".md" or ".json" or ".csv" or ".tsv")details+="\r\n\r\n"+Clip(DecodeText(result.Output),3500);
        await SaveDocumentCopy(ext,question,new(title,[tool with{text=tool.text+"\r\n"+details}]),null,result,"",ct);
    }
    static byte[] RunFileTool(string ext,DocChange tool,FilePart[] files){
        if(!FileOutput(ext)||files.Length is <1 or >5||files.Sum(f=>(long)f.Data.Length)>FileLimit)throw BadChange("Избери до 5 файла, общо до 25 MB.");
        var f=files[0];
        string src=Path.GetExtension(f.Name).ToLowerInvariant();
        bool pictures=files.All(x=>ScanImage(x.Name));
        string arg=tool.text;
        if(files.Length>1&&tool.at is not ("zip" or "diff" or "merge")&&!(pictures&&tool.at=="convert"&&ext==".pdf"))
            throw BadChange("Избери само един файл.");
        byte[] Transform(){
            using var output=new MemoryStream();
            switch(tool.at){
                case "zip" when arg=="":
                    var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    using(var z=new ZipArchive(output,ZipArchiveMode.Create,true))
                        foreach(var item in files){
                            if(Path.GetFileName(item.Name)!=item.Name||!names.Add(item.Name))throw BadChange("Избери файлове с различни имена.");
                            using var entry=z.CreateEntry(item.Name).Open();entry.Write(item.Data);
                        }
                    return output.ToArray();
                case "unzip" when src==".zip":{
                    if(arg.Split('/').Any(s=>s is "" or "." or ".."||s.IndexOfAny(Path.GetInvalidFileNameChars())>=0))throw BadChange("Невалидно име в архива.");
                    using var z=new ZipArchive(new MemoryStream(f.Data),ZipArchiveMode.Read);
                    DocumentReader.ValidateZip(z);
                    var hits=z.Entries.Where(x=>x.FullName==arg).ToArray();
                    if(hits.Length!=1||hits[0].Length>FileLimit)throw BadChange("Посочи точното име на един файл до 25 MB.");
                    using var entry=hits[0].Open();entry.CopyTo(output);
                    if(output.Length!=hits[0].Length)throw BadChange("Непълен файл.");
                    byte[] unpacked=output.ToArray();
                    if(Delimited(ext))ReadGrid(ext,unpacked);
                    return unpacked;
                }
                case "diff" when files.Length==2&&arg==""&&files.All(x=>Plain(Path.GetExtension(x.Name))):{
                    var a=DecodeText(f.Data).ReplaceLineEndings("\n").Split('\n');
                    var b=DecodeText(files[1].Data).ReplaceLineEndings("\n").Split('\n');
                    var diff=new StringBuilder();
                    for(int i=0;i<Math.Max(a.Length,b.Length);i++){
                        if(a.ElementAtOrDefault(i)==b.ElementAtOrDefault(i))continue;
                        diff.AppendLine($"Ред {i+1}");
                        if(i<a.Length)diff.AppendLine("- "+a[i]);
                        if(i<b.Length)diff.AppendLine("+ "+b[i]);
                        if(diff.Length>4000000)throw BadChange("Твърде много разлики.");
                    }
                    return Encoding.UTF8.GetBytes(diff.Length==0?"Редовете съвпадат.":diff.ToString());
                }
                case "merge" when files.Length>=2&&arg==""&&files.All(x=>x.Name.EndsWith(".pdf",StringComparison.OrdinalIgnoreCase)):return CombinePages(files,null);
                case "pages" when src==".pdf":return CombinePages(files,arg);
                case "convert" when pictures&&ext==".pdf":return PhotosPdf(files);
                case "convert" when pictures&&ext is ".jpg" or ".png" or ".bmp":
                case "resize" or "crop" or "rotate" when pictures:return TransformPhoto(f.Data,tool,ext);
                case "chart" when arg==""&&src is ".csv" or ".tsv" or ".xlsx" or ".xls" or ".json":
                case "convert" when src is ".csv" or ".tsv" or ".xlsx" or ".xls" or ".json" && ext is ".csv" or ".tsv" or ".xlsx" or ".json" or ".docx":{
                    var rows=ReadGrid(src,f.Data);
                    if(tool.at=="chart")return ChartPng(rows);
                    if(ext==".docx"){
                        if(rows.Any(r=>r.Any(s=>s.IndexOfAny(['|','\r','\n'])>=0))||rows[0].Length is <2 or >12||rows[0][0]==""&&rows[0][^1]=="")
                            throw BadChange("За Word избери 2 до 12 колони без символ | или нов ред в клетките и с ясни заглавия.");
                        var table=string.Join("\n",rows.Select(r=>"|"+string.Join("|",r)+"|"));
                        if(WordTable(table).Elements<DocumentFormat.OpenXml.Wordprocessing.TableRow>().Count()!=rows.Count)throw BadChange("Невъзможен пренос на всички редове.");
                        return RenderDocument(ext,new(null,new("Таблица",[new("table","",table)])));
                    }
                    if(Delimited(ext))return Encoding.UTF8.GetBytes(GridText(rows,ext));
                    if(ext==".json")return JsonSerializer.SerializeToUtf8Bytes(rows);
                    if(rows.Count*rows[0].Length>20000)throw BadChange("За преобразуване в Excel избери до 20 000 клетки.");
                    var cells=rows.SelectMany((row,i)=>row.Select((v,j)=>new DocChange("cell",ColumnName(j+1)+(i+1),v))).ToList();
                    return RenderDocument(ext,new(null,new("Таблица",cells)));
                }
                case "convert" when ext is ".md" or ".txt" or ".docx" or ".pdf":{
                    string text=Plain(src)?DecodeText(f.Data):string.Join("\n",new DocumentReader().Read(new MemoryStream(f.Data),src).Parts.Where(p=>!p.Statistic).Select(p=>p.Text));
                    if(string.IsNullOrWhiteSpace(text))throw BadChange("Не намерих текст за експорт.");
                    if(Plain(ext))return Encoding.UTF8.GetBytes(text);
                    if(text.Length>250000)throw BadChange("За Word и PDF избери до 250 000 знака.");
                    return RenderDocument(ext,new(null,new("",ext==".pdf"?[new("page","",text)]:text.ReplaceLineEndings("\n").Split('\n').Select(t=>new DocChange("paragraph","",t)).ToList())));
                }
                default:throw BadChange("Провери броя и вида на прикачените файлове и аргументите. Виж /files.");
            }
        }
        var result=Transform();
        if(result.Length is 0 or >FileLimit)throw BadChange("Резултатът трябва да е непразен и до 25 MB.");
        return result;
    }
}
