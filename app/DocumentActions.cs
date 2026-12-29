using System.Diagnostics;
using System.Text.Json;

partial class Pilot {
    static string WrittenFolder=>Path.Combine(DefaultFolder,"Документи");
    readonly Dictionary<string,string> docActions=new();
    static bool WrittenFile(string path){
        try{
            return Path.GetDirectoryName(Path.GetFullPath(path))==WrittenFolder&&Path.GetFileName(path).StartsWith("LP-",StringComparison.Ordinal)
                &&FileOutput(Path.GetExtension(path))&&File.Exists(path)&&!File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint);
        }catch{return false;}
    }
    bool RestoreEditTarget(string text){
        if(replayedDocument is not {} path || current==null || Path.GetDirectoryName(current)!=archive ||
            history.LastOrDefault(t=>t.role=="assistant"&&t.Document!=null)?.Document!=path)return false;
        string q=text.Trim();
        bool explicitEdit=q.StartsWith("/doc ",StringComparison.OrdinalIgnoreCase);
        if(!explicitEdit&&(!AttachedRevision(q)||DocumentIntent(q) is {Edit:false}||
            !System.Text.RegularExpressions.Regex.IsMatch(q,@"(?i)\b(?:оферт\w*|таблиц\w*|документ\w*|файл\w*|абзац\w*|страниц\w*|слайд\w*|клетк\w*|график\w*|диаграм\w*|формул\w*|текст\w*|цен\w*|валидност\w*|ДДС|го|я)\b|^(?:замени|смени|редактирай|форматирай|преработи|съкрати)\b")||
            System.Text.RegularExpressions.Regex.IsMatch(q,@"(?i)\b(?:програма\w*|код\w*|приложение\w*|сайт\w*|нов[ао]? (?:файл|документ|оферта|презентация))\b")))return false;
        try{
            if(!WrittenFile(path)||Linked(WrittenFolder)||new FileInfo(path).Length>FileLimit)
                throw BadChange("Последният документ е преместен или недостъпен. Прикачи правилния файл.");
            documents.Add(new(path));
            RefreshDocuments();
            replayedDocument=null;
            return false;
        }catch(Exception e){Say("LocalPilot",e.Message);return true;}
    }
    void DocumentAction(string command,string token){
        if(!docActions.TryGetValue(token,out var path))return;
        try{
            if(!WrittenFile(path)){Inform("Не намирам файла в папката с документи.");return;}
            if(command=="canvasDoc"){OpenCanvas(file:path);return;}
            if(command is "previewDoc" or "versionsDoc"){ShowFilePane(path,command=="versionsDoc");return;}
            if(command=="editDoc"){
                if(active!=null){Inform("Изчакай текущата задача.");return;}
                if((photo!=null||documents.Any(d=>d.FileName!=path))&&!AskUser(Notice.Info,"Да сменя ли прикачените файлове?","Ще остане само избраният файл.","Продължи",path))return;
                AttachFiles([path]);if(input.TextLength==0){input.Text=photo!=null&&comfy.Enabled?"/img2img ":Writable(Path.GetExtension(path))?"/doc ":"";input.SelectionStart=input.TextLength;}input.Focus();return;
            }
            if(command=="showDoc")Process.Start(new ProcessStartInfo("explorer.exe","/select,\""+path+"\""){UseShellExecute=true});
            if(command=="openDoc"&&Plain(Path.GetExtension(path))&&!Delimited(Path.GetExtension(path))){Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"notepad.exe")){UseShellExecute=false,ArgumentList={path}});return;}
            if(command=="openDoc")Process.Start(new ProcessStartInfo(path){UseShellExecute=true});
        }catch(Exception e){Inform(e.Message,true);}
    }
    ToolStripMenuItem WritingMenu(){
        var menu=new ToolStripMenuItem("Файлове");
        menu.DropDownItems.Add("Canvas · текст и код",null,(_,_)=>OpenCanvas());
        foreach(var (label,cmd) in new[]{("Word","word"),("Excel","excel"),("PDF","pdf"),("PowerPoint","pptx")})
            menu.DropDownItems.Add(label,null,(_,_)=>{
                if(active!=null)return;
                input.Text="/"+cmd+" създай "+input.Text;
                input.SelectionStart=input.TextLength;input.Focus();
            });
        foreach(var group in FileCommands.GroupBy(x=>x.Group)){
            var submenu=new ToolStripMenuItem(group.Key);
            foreach(var entry in group)submenu.DropDownItems.Add(entry.Label,null,(_,_)=>UseFileCommand(entry.Prefix));
            menu.DropDownItems.Add(submenu);
        }
        return menu;
    }
    static string DescribeChange(DocChange change){
        var label=change.op switch{
            "replace"=>"Замени навсякъде","page"=>"Добави страница","slide"=>"Добави слайд","rotate"=>"Завърти страница",
            "delete"=>"Изтрий","rewrite"=>"Пренапиши страница","heading"=>"Заглавие","cell"=>"Клетка","formula"=>"Формула","chart"=>"Графика","report"=>"Финансов отчет с печалба, марж и графика",
            "tool"=>"Операция","content"=>"Съдържание","append"=>"Добави в края","remove"=>"Изтрий редове","lines"=>"Промени редове","insert"=>"Вмъкни преди ред",
            "table"=>change.at==""?"Добави таблица":"Замени с таблица абзаци","row"=>"Ред",_=>"Абзац"
        };
        return label+(change.at==""?"":"  „"+change.at+"“")+(change.text==""?"":"  →  "+change.text);
    }
    async Task WriteFromChat(WriteIntent intent,string question,string name,CancellationToken ct){
        var (ext,task,edit,direct)=intent;
        if(direct?.changes is [{op:"tool"} tool]){await ProcessFiles(ext,question,tool,ct);return;}
        if(!Writable(ext)||edit&&(documents.Count!=1||!Path.GetExtension(documents[0].Name).Equals(ext,StringComparison.OrdinalIgnoreCase)))
            throw BadChange("За редакция прикачи един файл в избрания формат. Виж „Файлове“ за поддържаните операции. За нов файл напиши например /word създай отчет.");
        if(task==""){Say("LocalPilot","Опиши какво да съдържа файлът след командата или прикачи документ и опиши промяната.");return;}
        string? path=edit?documents[0].FileName:null;
        using var original=path==null?null:new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(original?.Length>FileLimit)throw BadChange("Файлът е над 25 MB.");
        if(edit&&direct==null&&ext==".docx"&&DocumentLanguage(task)=="bg"&&!WantsVat(task)&&System.Text.RegularExpressions.Regex.IsMatch(task,@"(?i)валидност|срок"))
            direct=ChangeValidity(await ExtractDocument(path!,ct),task);
        if(edit&&direct==null&&ext==".docx"&&DocumentLanguage(task)=="bg"&&WantsVat(task)){
            var dataSet=await ExtractDocument(path!,ct);
            var rate=VatRate(task)??VatRate(string.Join("\n",dataSet.Parts.Select(p=>p.Text)))??ChooseRate();
            if(rate==null){input.Text=question;Say("LocalPilot","Отказано. Няма записан файл.");return;}
            if(WantsTable(task)){
                direct=PriceTable(dataSet,task,rate.Value)??ProseOffer(dataSet,task,rate.Value);
                if(direct==null)throw BadChange("Не мога да потвърдя еднозначно сумите. Посочи отделно количеството, единичната цена и общата сума без ДДС за една позиция.");
            }
            intent=intent with{TaskText=task+"\nИзползвай ставка ДДС "+rate.Value+"%."};
        }
        if(direct==null&&name=="Изчисление")throw BadChange("Не открих еднозначна промяна. Включи Ollama за редакция по описание.");
        byte[]? bytes=null;
        if(original!=null){bytes=new byte[original.Length];await original.ReadExactlyAsync(bytes,ct);}
        DocPlan plan;
        ReadResult result;
        string feedback="",languageNote="",previousProblem="";
        var tried=new HashSet<string>();
        var reviewer=ResolveAgent(AgentRole.Quality,name);
        Say("LocalPilot","Инструмент · "+ext.TrimStart('.').ToUpperInvariant()+(edit?" · редакция":" · нов файл"),step:true);
        if(direct!=null&&ext==".docx"&&direct.changes.Any(c=>c.text.StartsWith("Общо без ДДС:")))
            Say("LocalPilot","Изчислих позициите · "+direct.changes.First(c=>c.text.StartsWith("Общо без ДДС:")).text,step:true);
        var rejected=new HashSet<string>();
        if(direct==null)Say("LocalPilot","Създаване · "+name+"   Проверка · "+reviewer,step:true);
        for(int attempt=1;;attempt++){
            ct.ThrowIfCancellationRequested();
            try{
                plan=direct??await ComposeDocument(intent,name,ct,feedback);
                if(direct==null&&!tried.Add(JsonSerializer.Serialize(plan.changes)))throw BadChange("Повторено предложение. Използвай друг подход.");
                ct.ThrowIfCancellationRequested();
                if(plan.title==null||plan.changes==null||plan.changes.Count is <1 or >500||
                   plan.changes.Any(c=>c==null||c.text==null||c.at==null||!Operations(ext,edit).Contains(c.op))||
                   plan.changes.Sum(c=>(long)c.text.Length+c.at.Length)>250000)
                    throw BadChange("Невалиден или прекалено голям списък с промени. Раздели задачата.");
                if(ext==".docx"&&direct==null&&WantsTable(task)&&!plan.changes.Any(c=>c.op=="table")&&
                    !System.Text.RegularExpressions.Regex.IsMatch(task,@"(?i)в таблицата|от таблицата|във? ред|клетка|без таблица"))
                    throw BadChange("Моделът не предложи действителна таблица. Не съм записал непълна редакция.");
                if(ext==".xlsx"&&direct==null){
                    bool report=plan.changes.Any(c=>c.op=="report");
                    if(!report&&!plan.changes.Any(c=>c.op=="chart")&&System.Text.RegularExpressions.Regex.IsMatch(task,@"(?i)\b(?:добави|вмъкни|създай|направи|със?)\s+(?:линейна |колонна |кръгова |стълбовидна )?(?:графика|диаграма)\b"))
                        throw BadChange("Липсва поисканата графика. Използвай операция chart след данните.");
                    if(!report&&!plan.changes.Any(c=>c.op=="formula")&&System.Text.RegularExpressions.Regex.IsMatch(task,@"(?i)\b(?:добави|вмъкни|задай|със?)\s+формул[аи]\b"))
                        throw BadChange("Липсва поисканата формула. Използвай операция formula.");
                    if(plan.changes.Any(c=>c.op=="cell"&&c.text.TrimStart().StartsWith('=')||c.op=="row"&&c.text.Split('|').Any(v=>v.TrimStart().StartsWith('='))))
                        throw BadChange("Използвай отделна операция formula за всяка формула.");
                }
                if(ext==".xlsx")plan=plan with{changes=plan.changes.Select(c=>c.op=="row"&&c.at is "default" or "append" or "end"?c with{at=""}:c).ToList()};
                if(!edit&&direct==null)CheckRequirements(ext,task,plan);
                string written=WrittenText(plan,edit);
                if(direct==null&&!edit&&Prose(ext))CheckEquations(written);
                languageNote=Prose(ext)?LanguageIssue(written,task):"";
                if(direct==null&&languageNote!="")throw BadChange(languageNote);
                status.Text="Проверявам документа преди запис…";
                using var data=new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(new WriteJob(bytes,plan,task)));
                result=await RunDocumentWorker(data,ext,true,ct);
                if(!edit){
                    string check=ext switch{
                        ".pdf"=>"Визуална проверка на PDF · начало, среда и край",
                        ".docx" when plan.changes.Any(c=>c.op=="table")=>"Проверих клетките и оразмерих колоните на таблицата",
                        ".pptx"=>"Проверих дали текстът се побира в полетата",
                        ".xlsx"=>"Оразмерих колоните и проверих изчисленията",
                        _=>""};
                    if(check!="")Say("LocalPilot",check,step:true);
                }
                bool language=direct==null&&Prose(ext)&&System.Text.RegularExpressions.Regex.IsMatch(written,@"\p{L}{2,}[\s,]+\p{L}{2,}");
                bool coverage=direct==null&&(inFileWorkflow||InAuto&&agentSettings.ReviewServer!=""||ComplexRequest(task));
                async Task<string> Language(){
                    try{
                        var note=await Proofread(reviewer,written,task,ct);
                        return note+(written.Length>4800?" Проверен е откъс от първите 4800 знака.":"");
                    }catch(Exception)when(!ct.IsCancellationRequested){
                        return "Моделът не завърши езиковата проверка. Прегледай текста преди запис.";
                    }
                }
                var partner=language&&coverage?ParallelReviewer():null;
                if(partner!=null){
                    var payload=CoveragePayload(ext,task,plan);
                    if(AskUser(Notice.Access,"Да проверя ли паралелно?","Основният модел проверява езика. Вторият получава показаните данни за проверка на изискванията. Използвай доверена мрежа. HTTP е некриптиран.","Провери",partner.Label(),payload)){
                        Say("LocalPilot","Език · "+reviewer+"   Изисквания · "+partner.Label(),step:true);
                        var check=ParallelCoverage(partner,ext,payload,reviewer,ct);
                        var proof=Language();
                        await Task.WhenAll(check,proof);
                        languageNote=await proof;
                        language=false;
                        Say("LocalPilot","Проверих изискванията за документа.",step:true);
                    }else{
                        CheckReview(await CoverageQuery(reviewer,payload,ct,null),ext);
                    }
                }else if(coverage){
                    await CheckCoverage(reviewer,ext,task,plan,ct);
                    Say("LocalPilot","Проверих изискванията · "+reviewer,step:true);
                }
                if(ext==".docx"&&edit&&direct==null){
                    status.Text="Сверявам редакцията със задачата…";
                    await ReviewWordEdit(reviewer,task,plan,result.Output!,ct);
                }
                if(language){
                    status.Text="Проверявам езика, правописа и граматиката…";
                    languageNote=await Language();
                }
                ct.ThrowIfCancellationRequested();
                break;
            }catch(InvalidDataException ex)when(direct==null&&attempt<3){
                feedback=Clip(ex.Message,250);
                rejected.Add(name);
                if(InAuto&&profiles.Where(p=>p.Text&&!rejected.Contains(p.Id)).OrderByDescending(p=>p.Id==reviewer).ThenByDescending(p=>p.Score(Job.Reviewer)).FirstOrDefault() is {} alt){
                    name=alt.Id;Say("LocalPilot","Продължавам от оригинала с "+name,step:true);
                    reviewer=ResolveAgent(AgentRole.Quality,name);
                }else if(feedback.StartsWith("Повторено")){
                    feedback="Повторен план. Изгради нов план от отделни операции. Поправи първоначалния проблем · "+Clip(previousProblem,160);
                }
                previousProblem=feedback;
                Say("LocalPilot",$"Поправям предложението за {ext.TrimStart('.').ToUpperInvariant()} · {attempt+1}/3 · {feedback}",step:true);
            }
        }
        await SaveDocumentCopy(ext,question,plan,path,result,languageNote,ct);
        if(direct==null&&lastSavedFile!=null)RememberWriter(ext,name);
    }
    async Task SaveDocumentCopy(string ext,string question,DocPlan plan,string? path,ReadResult result,string languageNote,CancellationToken ct,bool canvas=false){
        bool edit=path!=null;
        string title=edit&&!canvas?Path.GetFileNameWithoutExtension(path)!:plan.title;
        if(title.StartsWith("LP-")&&title.Length>26)title=System.Text.RegularExpressions.Regex.Replace(title,@"^LP-(.*)-\d{8}-\d{6}-[a-f0-9]{8}$","$1");
        title=new string(title.Where(c=>char.IsLetterOrDigit(c)||c is ' ' or '-' or '_').Take(48).ToArray()).Trim();
        if(title=="")title="Документ";
        string destination=Path.Combine(WrittenFolder,$"LP-{title}-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..8]}{ext}");
        bool reflow=ext==".pdf"&&plan.changes.Any(c=>c.op is "replace" or "rewrite");
        string info=reflow?"Засегнатите PDF страници се създават наново само от текст. Губят снимки и оформление. Не използвай за заличаване на поверителни данни.":
            edit?"Оригиналът остава непроменен. Провери предложените промени.":"Провери съдържанието на новия файл.";
        var preview=(edit?"Източник • "+Path.GetFileName(path):"Заглавие • "+plan.title)+"\r\n\r\n"+string.Join("\r\n\r\n",plan.changes.Select(DescribeChange));
        if(languageNote!=""){
            preview="Езикова проверка • "+languageNote.Trim()+"\r\n\r\n"+preview;
            Say("LocalPilot","Езикова проверка • "+languageNote.Trim(),step:true);
        }
        if(Observing)throw BadChange("Режим „Наблюдение“ не разрешава запис.");
        if(versionSource==null&&!AutoCopy(ext,plan)&&!AskUser(Notice.Write,edit?"Да запиша ли ново копие?":"Да създам ли файла?",info,"Запази",destination,preview)){
            Say("LocalPilot","Отказано. Няма записан файл.");if(!canvas&&input.TextLength==0)input.Text=question;return;
        }
        ct.ThrowIfCancellationRequested();
        Directory.CreateDirectory(WrittenFolder);
        await using(var file=new FileStream(destination,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None)){
            try{
                await file.WriteAsync(result.Output!,ct);await file.FlushAsync(ct);
                file.Position=0;
                var hash=await System.Security.Cryptography.SHA256.HashDataAsync(file,ct);
                if(!hash.SequenceEqual(System.Security.Cryptography.SHA256.HashData(result.Output!)))throw BadChange("Записът не съвпада с проверения файл.");
            }
            catch{file.Close();File.Delete(destination);throw;}
        }
        lastSavedFile=destination;
        try{
            string? parent=path??versionSource;
            if(parent==null&&documents.Count==1&&plan.changes is [{op:"tool",at:"rotate" or "resize" or "crop" or "pages"}])
                parent=documents[0].FileName;
            TrackFileVersion(destination,parent,result.Output!);
        }catch(Exception ex){Diagnostics.Error("file.version",ex);Say("LocalPilot","Копието е записано, но историята на версиите е недостъпна.");}
        var prompt=question+(canvas||documents.Count==0?"":"\n📎 "+string.Join(", ",documents.Select(d=>d.Name)));
        replayedDocument=null;
        if(!canvas||photo==null&&(documents.Count==0||documents.Count==1&&documents[0].FileName==path)){
            documents.Clear();documents.Add(new(destination));RefreshDocuments();
        }
        string message=(edit?"Записах ново копие":"Създадох файл")+" • **"+Path.GetFileName(destination)+"**\n\n"+
            (canvas?"Записано от Canvas. Отвори копието или сравни версиите по-долу.":"Отвори новия файл от бутона по-долу. Следващите промени ще са върху него.")+
            (reflow?"\n\n"+info:"")+(ext==".xlsx"?"\n\nExcel ще преизчисли формулите при отваряне.":"");
        Say("LocalPilot",message,document:destination);
        if(filePane is {IsDisposed:false}&&filePane!=canvasHost&&!driving&&!building)try{ShowFilePane(destination,false);}catch(Exception e){Diagnostics.Error("file.preview",e);}
        history.Add(new("user",prompt));history.Add(new("assistant",message,Document:destination));Persist();
    }
}
