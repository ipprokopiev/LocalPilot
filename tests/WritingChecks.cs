using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using System.Text.Json;

static class WritingChecks {
    [STAThread] static void Main(string[] args){
        if(args.Length==2){Pilot.TestWorker(args[1],args[0]=="--document-write");return;}
        ApplicationConfiguration.Initialize();Pilot.TestWriting();
    }
}
partial class Pilot {
    internal static void TestWorker(string ext,bool write)=>DocumentWorker(ext,write);
    static void CheckWritten(bool ok,string what){
        if(!ok)throw new Exception(what);
        Console.WriteLine("PASS "+what);
    }
    static void ValidateWritten(string file){
        if(Path.GetExtension(file) is not (".docx" or ".xlsx" or ".pptx"))return;
        using OpenXmlPackage pkg=Path.GetExtension(file) switch{
            ".docx"=>WordprocessingDocument.Open(file,false),
            ".xlsx"=>SpreadsheetDocument.Open(file,false),
            _=>PresentationDocument.Open(file,false)
        };
        var errors=new OpenXmlValidator().Validate(pkg).Take(4).Select(e=>e.Path?.XPath+" "+e.Description).ToArray();
        CheckWritten(errors.Length==0,"Office schema "+string.Join("\n",errors));
    }
    sealed class FileTeamTest:HttpMessageHandler {
        public List<string> Calls=[];
        int checks;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct){
            var obj=System.Text.Json.Nodes.JsonNode.Parse(await req.Content!.ReadAsStringAsync(ct))!;
            var fields=obj["format"]?["properties"]?.AsObject()??throw new Exception("schema expected");
            var role=obj["model"]!.ToString();
            Calls.Add(role+":"+fields.First().Key);
            string reply;
            if(fields.ContainsKey("parts"))reply="""{"parts":["JSON","CSV"]}""";
            else if(fields.ContainsKey("missing"))reply=++checks==1?"""{"missing":["Липсва цена 12"]}""":"""{"missing":[]}""";
            else if(fields.ContainsKey("changes")){
                bool csv=obj["messages"]![0]!["content"]!.ToString().Contains(".csv");
                var value=csv?"Име,Цена\nКафе,12":checks==0?"{}":"{\"цена\":12}";
                reply=JsonSerializer.Serialize(new{title="Данни",changes=new[]{new{op="content",at="",text=value}}});
            }else throw new Exception("unexpected tool");
            return new(){Content=new StringContent(JsonSerializer.Serialize(new{message=new{content=reply},done=true})+"\n")};
        }
    }
    internal static void TestWriting(){
        var first=RenderDocument(".pdf",new(null,new("Тест",[new("page","","Първи")])));
        RenderDocument(".pdf",new(first,new("Тест",[new("replace","Първи","Втори")])));
        CombinePages([new("a.pdf",first),new("b.pdf",first)],null);
        root=Directory.CreateTempSubdirectory("LP-write-").FullName;
        using var form=new Pilot();Exception? error=null;
        form.Shown+=async(_,_)=>{
            try{
                await Task.Delay(2600);form.detect.Stop();form.resourceClock.Stop();
                form.ClearChat();form.save.Checked=false;
                bool approve=true;int declineAt=0;
                using var timer=new System.Windows.Forms.Timer{Interval=120};
                timer.Tick+=(_,_)=>{
                    foreach(var dialog in form.OwnedForms.OfType<Sheet>()){
                        if(dialog.Text=="Да продължа ли от последния файл?"){dialog.DialogResult=DialogResult.OK;continue;}
                        if(dialog.Controls.OfType<Button>().Any(b=>b.Text=="Възстанови"))dialog.DialogResult=DialogResult.OK;
                        if(dialog.Text=="Ставка на ДДС"){
                            dialog.Controls.OfType<TextBox>().Single().Text="20";
                            dialog.Controls.OfType<Button>().Single(b=>b.Text=="Продължи").PerformClick();
                        }
                        if(dialog.Controls.OfType<Button>().Any(b=>b.Text=="Запази"))
                            dialog.DialogResult=approve&&(declineAt==0||--declineAt!=0)?DialogResult.OK:DialogResult.Cancel;
                    }
                };
                timer.Start();
                async Task<string> Send(string message,string expected){
                    var count=form.history.Count;
                    form.input.Text=message;await form.Run();
                    if(form.history.Count==count)throw new Exception(message+" "+form.log.Text);
                    var path=form.history.Last().Document!;
                    ValidateWritten(path);
                    var parsed=await ExtractDocument(path,default);
                    CheckWritten(parsed.Parts.Any(p=>p.Text.Contains(expected)),message+" "+string.Join(" ",parsed.Parts.Select(p=>p.Text)).Substring(0,Math.Min(40,parsed.Parts[0].Text.Length)));
                    return path;
                }
                var report=await Send("/excel финансов отчет:\nЯнуари|1000,50|600,50\nФевруари|500|600\nМарт|0|50","Печалба");
                double Cached(string file,string key){
                    using var pkg=SpreadsheetDocument.Open(file,false);
                    var cell=pkg.WorkbookPart!.WorksheetParts.First().Worksheet!.Descendants<DocumentFormat.OpenXml.Spreadsheet.Cell>().Single(c=>c.CellReference!.Value==key);
                    return cell.CellValue==null?double.NaN:double.Parse(cell.CellValue.Text,System.Globalization.CultureInfo.InvariantCulture);
                }
                CheckWritten(Cached(report,"D5")==250&&Math.Abs(Cached(report,"E5")-250/1500.5)<1e-10,"profit and weighted margin");
                CheckWritten(double.IsNaN(Cached(report,"E4")),"zero revenue has no margin");
                var revised=await Send("Задай B3 = 800","Февруари");
                CheckWritten(Cached(revised,"D5")==550&&Cached(report,"D5")==250,"recalculate after edit and retain original");
                await Send("Добави линейна графика A1:C4 Тенденция","Януари");
                await Send("Добави кръгова диаграма A1:B4 Приходи","Март");
                var finalReport=await Send("F2 = ROUND(B2*20%,2)","Януари");
                CheckWritten(Math.Abs(Cached(finalReport,"F2")-200.1)<1e-9,"round and percent");
                using(var pkg=SpreadsheetDocument.Open(finalReport,false))
                    CheckWritten(pkg.WorkbookPart!.WorksheetParts.First().DrawingsPart!.ChartParts.Count()==3,"all three charts retained");
                Console.WriteLine("EXCEL_TEST "+finalReport);
                foreach(var badPlan in new DocPlan[]{
                    new("Cycle",[new("formula","A1","B1"),new("formula","B1","A1")]),
                    new("Missing",[new("report","","Май|100|")]),
                    new("Chart",[new("row","","Име|Сума"),new("chart","A1:B2","column|Липса")])
                }){
                    try{RenderDocument(".xlsx",new(null,badPlan));throw new Exception("accepted "+badPlan.title);}
                    catch(InvalidDataException){CheckWritten(true,"reject "+badPlan.title);}
                }
                foreach(var bad in new[]{"B2/0","WEBSERVICE(A1)","SUM(A1:A5)","B2+","[book]Лист!B2","SUM(A2:XFD1048576)","SUM(A2:XFE5)"}){
                    try{RenderDocument(".xlsx",new(null,new("x",[new("formula","A1",bad)])));throw new Exception("accepted "+bad);}
                    catch(InvalidDataException){CheckWritten(true,"reject "+bad);}
                }
                form.ClearDocuments();form.ClearChat();
                var textPath=await Send("/txt текст: Здравей\nВтори","Втори");
                var newText=await Send("/doc замени ред 2: Промяна","Промяна");
                var revisions=FileVersions(newText);
                CheckWritten(revisions.Count==2&&DecodeText(await RevisionBytes(revisions[1],default)).EndsWith("Втори"),"version chain and verified restore input");
                CheckWritten(Difference("a","b").Contains("+ b"),"revision diff");
                CheckWritten(PreviewBytes(".pdf",first,1).Length>1000,"PDF page renderer");
                CheckWritten(DecodeText(PreviewBytes(".html","<script>alert(1)</script>"u8.ToArray(),1)).Contains("&lt;script&gt;"),"isolated HTML");
                form.SetAutonomy(Autonomy.Timed,5);
                CheckWritten(form.AutoCopy(".docx",new("",[]))&&!form.AutoCopy(".py",new("",[])),"timed copies");
                form.copyUntil=0;
                CheckWritten(!form.AutoCopy(".docx",new("",[])),"grant expired");
                form.SetAutonomy(Autonomy.Observe);
                CheckWritten(form.BlockedInObserve("/word текст: проба")&&!form.BlockedInObserve("Какво пише в документа?"),"observe");
                form.SetAutonomy(Autonomy.Standard);
                CheckWritten(File.ReadAllText(textPath).EndsWith("Втори"),"original preserved");
                form.ShowFilePane(newText,true);
                for(int spin=0;spin<120&&!form.filePane!.Controls.OfType<Panel>().SelectMany(c=>c.Controls.OfType<Microsoft.Web.WebView2.WinForms.WebView2>()).Any(w=>w.CoreWebView2!=null);spin++)await Task.Delay(100);
                var preview=form.filePane!.Controls.OfType<Panel>().SelectMany(c=>c.Controls.OfType<Microsoft.Web.WebView2.WinForms.WebView2>()).Single();
                string displayed="";
                for(int spin=0;spin<60;spin++){
                    await Task.Delay(100);
                    displayed=await preview.ExecuteScriptAsync("document.body?.innerText.includes('Втори')");
                    if(displayed=="true")break;
                }
                Console.WriteLine("preview "+displayed+" "+form.filePane.Controls.OfType<Label>().Single().Text+" "+Clip(await preview.ExecuteScriptAsync("document.body?.innerText"),150));
                CheckWritten(preview.CoreWebView2!=null&&!preview.CoreWebView2.Settings.IsScriptEnabled&&displayed=="true","side pane actual previous version");
                form.filePane.Dispose();form.Side(false);
                await form.RestoreFile(newText,revisions[1],default);
                CheckWritten(form.lastSavedFile!=newText&&File.ReadAllText(form.lastSavedFile!).EndsWith("Втори")&&FileVersions(form.lastSavedFile!).Count==3,"restored as new version");
                form.ClearAttachment();form.AttachFiles([newText]);
                form.AttachFiles([textPath]);await Send("/diff","Промяна");
                form.ClearAttachment();
                await Send("/json данни: {\"id\":1}","id");
                await Send("/doc замени „1“ с „2“","2");
                form.ClearAttachment();
                form.input.Text="/txt текст: Старт\\n-> /doc добави накрая: Край\\n-> /convert docx".Replace("\\n","\n");
                await form.Run();
                CheckWritten(form.history.Last().Plan?.Caption=="Готово"&&form.documents.Single().Name.EndsWith(".docx"),"serial file chain");
                form.ClearAttachment();
                form.input.Text="/txt текст: Старт\\n-> /doc добави накрая: Б\\n-> /doc добави накрая: Б".Replace("\\n","\n");
                await form.Run();
                CheckWritten(form.history.Last().Plan?.Caption=="Незавършено"&&form.input.Text=="/doc добави накрая: Б"&&File.ReadAllText(form.documents.Single().FileName).Count(c=>c=='Б')==1,"loop stopped, checkpoint retained");
                form.input.Clear();form.ClearAttachment();
                var csv=await Send("/csv данни: Име|Цена\nКафе|12","Кафе");
                const string convertBoth="Преобразувай в XLSX и TSV";
                declineAt=2;form.input.Text=convertBoth;await form.Run();
                var firstCopy=form.documents.Single().FileName;
                CheckWritten(form.fileCheckpoint?.Saved.Count==1&&firstCopy.EndsWith(".xlsx"),"pause after first verified file");
                form.input.Text=convertBoth;await form.Run();
                CheckWritten(form.history.Last().Plan?.Caption=="Готово"&&form.documents.Single().Name.EndsWith(".tsv")&&
                    form.history.Where(t=>t.Document!=null).TakeLast(2).First().Document==firstCopy,"resume only missing output");
                form.ClearAttachment();form.AttachFiles([csv]);
                await Send("/doc B2=15","15");
                await Send("/convert xlsx","Кафе");
                await Send("преобразувай в csv","15");
                form.input.Text="/chart";await form.Run();
                using(var chart=Image.FromFile(form.history.Last().Document!))CheckWritten(chart.Width==1400,"chart");
                form.ClearAttachment();form.AttachFiles([csv]);
                await Send("/convert json","12");
                await Send("/convert tsv","Кафе");
                await Send("/convert word","Кафе");
                form.AttachFiles([textPath]);await Send("/zip",Path.GetFileName(textPath));
                var unpack=await Send("/unzip "+Path.GetFileName(textPath),"Втори");
                CheckWritten(File.ReadAllBytes(textPath).SequenceEqual(File.ReadAllBytes(unpack)),"ZIP byte equality");
                form.ClearAttachment();
                await Send("/py код: print(123)","print");
                await Send("/doc добави накрая: print(456)","456");
                await Send("/convert docx","456");
                await Send("/convert pdf","456");
                var second=Path.Combine(root,"other.pdf");File.WriteAllBytes(second,first);
                form.AttachFiles([second]);await Send("/merge","Първи");
                await Send("/pages 2","Първи");
                form.ClearAttachment();
                using(var bitmap=new Bitmap(90,60)){
                    using var png=new MemoryStream();bitmap.Save(png,System.Drawing.Imaging.ImageFormat.Png);
                    form.AttachPicture(png.ToArray(),"test.png");
                    foreach(var (cmd,w,h) in new[]{("/resize 60x60",60,40),("/crop 0 0 30 20",30,20),("/rotate 90",20,30),("/convert jpg",20,30)}){
                        form.input.Text=cmd;await form.Run();
                        using var picture=Image.FromFile(form.history.Last().Document!);
                        CheckWritten(picture.Width==w&&picture.Height==h,cmd);
                    }
                    var photoPdf=RunFileTool(".pdf",new("tool","convert","pdf"),[new("a.png",png.ToArray())]);
                    CheckWritten(photoPdf.Length>100,"photos pdf");
                }
                foreach(var (ext,value) in new[]{(".json","{"),(".xml","<!DOCTYPE a><a/>"),(".csv","a,b\n1"),(".csv","a,b\n=SUM(A1),3")}){
                    try{WritePlain(ext,null,new("test",[new("content","",value)]));throw new Exception("accepted invalid "+ext);}
                    catch(InvalidDataException){CheckWritten(true,"invalid "+ext);}
                }
                try{RunFileTool(".txt",new("tool","unzip","../test.txt"),[new("a.zip",[])]);throw new Exception("traversal");}
                catch(InvalidDataException){CheckWritten(true,"zip traversal rejected");}
                form.ClearAttachment();form.ClearChat();
                const string shortOffer=@"направи ми word оферта за 10 броя бял пла  по 5еур без ддс и 30 броя черен ппла по 4еур\";
                var plaPath=await Send(shortOffer,"Общо без ДДС: 170,00 €");
                using(var doc=WordprocessingDocument.Open(plaPath,false)){
                    var body=doc.MainDocumentPart!.Document!.Body!;
                    var cells=body.Elements<DocumentFormat.OpenXml.Wordprocessing.Table>().Single()
                        .Descendants<DocumentFormat.OpenXml.Wordprocessing.TableCell>().Skip(4).Select(c=>c.InnerText);
                    CheckWritten(cells.SequenceEqual(["Бял PLA","10","5,00 €","50,00 €","Черен PLA","30","4,00 €","120,00 €"])&&
                        !body.InnerText.Contains("Задача")&&!body.InnerText.Contains("направи ми"),"abbreviated euro, material and net totals");
                }
                if(Environment.GetEnvironmentVariable("LP_PLA_EXPORT") is string plaExport)File.Copy(plaPath,plaExport,true);
                CheckWritten(ItemizedWordOffer(shortOffer.TrimEnd('\\').Replace("ппла","плат").Replace("еур","ЕУР"))!.changes.Any(x=>x.text.Contains("Черен плат")),"preserve fabric");
                form.ClearAttachment();form.ClearChat();
                const string offerRequest="създай ми нова оферта в word от изотбг за 10 броя бял пла по 5 евро без ддс и 20 броя черен пла по 6,5 евро";
                var offerPath=await Send(offerRequest,"180,00 €");
                using(var doc=WordprocessingDocument.Open(offerPath,false)){
                    var body=doc.MainDocumentPart!.Document!.Body!;
                    var rows=body.Elements<DocumentFormat.OpenXml.Wordprocessing.Table>().Single()
                        .Elements<DocumentFormat.OpenXml.Wordprocessing.TableRow>()
                        .Select(r=>r.Elements<DocumentFormat.OpenXml.Wordprocessing.TableCell>().Select(c=>c.InnerText).ToArray()).ToArray();
                    CheckWritten(rows.Length==3&&rows[1].SequenceEqual(["Бял PLA","10","5,00 €","50,00 €"])&&
                        rows[2].SequenceEqual(["Черен PLA","20","6,50 €","130,00 €"])&&body.InnerText.Contains("ИЗОТБГ")&&
                        body.InnerText.Contains("Общо без ДДС: 180,00 €"),"verified both lines, supplier, net total");
                }
                if(Environment.GetEnvironmentVariable("LP_TEST_EXPORT") is string export)File.Copy(offerPath,export,true);
                form.ClearChat();
                CheckWritten(ItemizedWordOffer("Създай оферта за 3 бр. А по 1,20 евро, 4 бр. Б по 2,10 евро и 5 бр. В по 3 евро")!.changes.Any(x=>x.text=="Общо: 27,00 €"),"three products");
                CheckWritten(ItemizedWordOffer(offerRequest.Replace("6,5 евро","6,5 лв"))==null&&
                    ItemizedWordOffer(offerRequest+" и 2 броя лепило")==null,"reject mixed currencies or incomplete items");
                CheckWritten(WordTable("|А|Б|В|\n|---|---|---|\n|1|2||\n|Общо|3|").Descendants<DocumentFormat.OpenXml.Wordprocessing.TableCell>().Count()==9,"empty cell and short total");
                CheckWritten(WordTable("А\tБ\n1\t2").InnerText=="АБ12","tab-delimited table");
                try{WordTable("А|Б|В\n1|2");throw new Exception("accepted missing column");}
                catch(InvalidDataException ex){CheckWritten(ex.Message.Contains("Ред 2"),"specific invalid row");}
                const string bulgarian="Създай документ за клиента";
                CheckWritten(LanguageIssue("бял SUNLU PLA филament",bulgarian).Contains("филament"),"mixed alphabets");
                CheckWritten(LanguageIssue("SUNLU PLA High-Speed White 1,75 mm\nБял филамент • https://пример.bg/PLA",bulgarian)=="","brands, units and URL");
                CheckWritten(LanguageIssue("This is the final offer.",bulgarian)!="","English in Bulgarian");
                CheckWritten(LanguageIssue("Общая сумма заказа",bulgarian)!="","Russian in Bulgarian");
                CheckWritten(LanguageIssue("Валидноста на офертата",bulgarian)!="","Bulgarian spelling");
                CheckWritten(LanguageIssue("This is the final offer.","Създай оферта на английски")=="","explicit English");
                CheckWritten(LanguageIssue("Това е офертата.","Създай оферта на английски")!="","wrong translation");
                CheckWritten(LanguageIssue("Това е офертата.\nThis is the offer.","Двуезична оферта")=="","bilingual");
                CheckWritten(WrittenText(new("X",[new("formula","B2","=SUM(A1:A5)"),new("replace","филament","филамент")]),true)=="филамент","exclude selectors and formulas");
                const string request="направи офертата в таблица сметни цена с ДДС и валидност на офертата 7 дни";
                var fixedOffer=ReconcileOffer(new("Кратка оферта",[new("paragraph","","Обща сума: 900 евро"),new("paragraph","","Гаранция: 10 години")]),
                    "Създай Word файл с оферта за 100 броя бял SUNLU PLA филамент на цена 10 евро за брой без ДДС. Посочи количеството, единичната цена и общата сума на отделни редове.");
                CheckWritten(fixedOffer.title.Contains("бял SUNLU PLA филамент")&&!fixedOffer.changes.Any(c=>c.text.Contains("Гаранция"))&&fixedOffer.changes.Any(c=>c.text.Contains("1000 евро")),"preserve item and repair arithmetic");
                var prose=new DocData([new("абзац 1","100 броя бял SUNLU PLA филамент на цена 10 евро за брой без ДДС"),
                    new("абзац 2","Обща сума: 1000,00 евро.")],[]);
                var price=ProseOffer(prose,request,20)!.changes.Single().text;
                CheckWritten(price.Contains("1 200,00 евро")&&price.Contains("12,00 евро")&&price.Contains("7 дни"),"prose price calculation");
                try{
                    ReadNetOffer("100 броя на цена 10 евро без ДДС. Обща сума 900 евро");
                    throw new Exception("bad total accepted");
                }catch(InvalidDataException){CheckWritten(true,"incorrect total rejected");}
                try{
                    RenderDocument(".docx",new(null,new("Срок",[new("paragraph","","Валидност 30 дни")]),"валидност 7 дни"));
                    throw new Exception("wrong duration accepted");
                }catch(InvalidDataException){CheckWritten(true,"incorrect duration rejected");}
                async Task ReopenOffer(string file){
                    var chat="test-"+Guid.NewGuid().ToString("N")+".json";
                    LocalStore.Write(Path.Combine(form.archive,chat),form.history);
                    form.ClearChat();form.SwitchThread(chat);
                    CheckWritten(form.documents.Count==0&&form.replayedDocument==file,"last document restored");
                    CheckWritten(!form.RestoreEditTarget("Каква е цената?")&&form.documents.Count==0,"ordinary question");
                    var updated=await Send(request,"1 200,00 евро");
                    CheckWritten(updated!=file&&form.documents.Single().FileName==updated,"edit after reopening");
                    form.ClearChat();
                    CheckWritten(form.replayedDocument==null,"new chat isolated");
                }
                var start=await Send("/word текст: Оферта\nКоличество: 100 броя\nЦена без ДДС: 10 евро\nОбща сума без ДДС: 1000 евро","100");
                await ReopenOffer(start);
                await Send("/word текст: Дневен ред","Дневен ред");
                await Send("Добави в края нов абзац с точния текст Среща в София","Среща в София");
                form.ClearChat();
                string source=Path.Combine(root,"Offer.docx");
                var provided=Environment.GetEnvironmentVariable("LP_TEST_OFFER");
                if(provided!=null)File.Copy(provided,source);
                else File.WriteAllBytes(source,RenderDocument(".docx",new(null,new("Оферта",[
                    new("paragraph","","Количество: 100 броя\nЦена без ДДС: 10 евро на брой\nОбща сума без ДДС: 1 000 евро\nЦената е валидна за 30 дни от изготвянето.\nПодпис")]))));
                var original=File.ReadAllBytes(source);
                form.AttachFiles([source]);
                foreach(string task in new[]{request,"Направи го по-кратко","искам да е в таблица","Може ли да я оформиш по-добре?","промени цената на 42","срокът да е 7 дни","/doc направи го по-ясно"})
                    CheckWritten(form.DocumentIntent(task) is {Edit:true,Ext:".docx"},"edit "+task);
                foreach(string task in new[]{"Как да направя таблица?","Колко е цената с ДДС?","Направи анализ на документа","Покажи таблицата само в чата","Обобщи текста","/find цена"})
                    CheckWritten(form.DocumentIntent(task)==null,"analysis "+task);
                CheckWritten(form.DocumentIntent("направи PDF от офертата") is {Edit:false,Ext:".pdf"},"conversion");
                CheckWritten(VatRate("с ДДС 9%")==9&&VatRate("20% ДДС")==20&&VatRate(request)==null,"VAT rate");
                var edited=await Send(request,"1 200,00 евро");
                using(var doc=WordprocessingDocument.Open(edited,false)){
                    var main=doc.MainDocumentPart!.Document!.Body!;
                    var table=main.Elements<DocumentFormat.OpenXml.Wordprocessing.Table>().Single();
                    CheckWritten(table.InnerText.Contains("12,00 евро")&&table.InnerText.Contains("200,00 евро")&&table.InnerText.Contains("20%"),"real Word table and calculated amounts");
                    CheckWritten(main.InnerText.Contains("7 дни")&&!main.InnerText.Contains("30 дни")&&main.InnerText.Contains(provided==null?"Подпис":"С уважение"),"replace validity and preserve closing");
                    CheckWritten(File.ReadAllBytes(source).SequenceEqual(original),"offer source unchanged");
                    Console.WriteLine("CHECKED "+edited);
                }
                await Send("валидност 14 дни","14 дни");
                foreach(var (q,edit) in new[]{
                    ("/word текст: Първи отчет","Замени „Първи“ с „Втори“"),
                    ("/excel данни: Име|Брой\nПърви|25","Задай A2 = Втори"),
                    ("/pptx слайд: Първи | Разходи","Замени „Първи“ с „Втори“"),
                    ("/pdf текст: Първи отчет","Замени „Първи“ с „Втори“")
                }){
                    form.ClearDocuments();
                    var before=await Send(q,"Първи");
                    var bytes=File.ReadAllBytes(before);
                    var after=await Send(edit,"Втори");
                    CheckWritten(before!=after&&bytes.SequenceEqual(File.ReadAllBytes(before)),"original preserved");
                    form.ClearDocuments();form.ResetFeed();
                    form.Replay(JsonSerializer.Deserialize<Turn>(JsonSerializer.Serialize(form.history.Last()))!);
                    form.DocumentAction("editDoc",form.docActions.Single().Key);
                    CheckWritten(form.documents.Single().FileName==after,"replay + attach");
                    if(after.EndsWith(".pdf")){
                        await Send("Добави страница: Допълнение","Допълнение");
                        await Send("Завърти страница 2 на 90 градуса","Втори");
                        await Send("Изтрий страница 2","Втори");
                    }
                    if(after.EndsWith(".xlsx"))await Send("B3 = SUM(B2:B2)","Втори");
                    if(after.EndsWith(".pptx")){
                        await Send("Добави слайд: Финал | Изводи","Изводи");
                        await Send("Изтрий слайд 1","Финал");
                    }
                }
                approve=false;
                var last=form.documents.Single();
                form.input.Text="Добави страница: Не записвай";await form.Run();
                CheckWritten(form.documents.Single()==last&&form.input.TextLength>0,"cancel");
                form.ClearDocuments();approve=true;
                CheckWritten(form.DocumentIntent("Създай презентация за Варна")?.Ext==".pptx"&&form.DocumentIntent("Как да създам PDF?")==null,"routing");
                if(Environment.GetEnvironmentVariable("LP_TEST_MODEL") is string model){
                    form.model.SelectedItem=model;
                    CheckWritten(form.Pick(Job.Summary)==model,"real model selected");
                    await Send("/py създай Python функция double_value, която удвоява аргумента си","double_value");
                    form.ClearAttachment();
                    var generated=await Send("Създай Word файл с оферта за 100 броя бял SUNLU PLA филамент на цена 10 евро за брой без ДДС. Посочи количеството, единичната цена и общата сума на отделни редове.","100");
                    await ReopenOffer(generated);
                }
                form.ClearAttachment();
                foreach(string invalid in new[]{"{}","bad","{\"missing\":[\"\"]}","{\"missing\":[\"липсва цена\"]}"}){
                    try{CheckReview(invalid,".txt");throw new Exception("accepted bad review");}
                    catch(InvalidDataException){CheckWritten(true,"unverified coverage rejected");}
                }
                var handler=new FileTeamTest();
                using var fake=new HttpClient(handler){BaseAddress=new Uri("http://127.0.0.1:11434/")};
                routineApi.Value=fake;
                try{
                    form.profiles=new[]{"Writer","Manager","Quality"}.Select(id=>new Profile(id,id,"2B",["completion"],Bytes:GiB)).ToList();
                    form.capacity=new Capacity(new LoadInfo(15,32*GiB,24*GiB,[]),[]);
                    form.agentSettings=new(new(){[AgentRole.Writer]="Writer",[AgentRole.Manager]="Manager",[AgentRole.Quality]="Quality"});
                    form.model.Items.Clear();form.model.Items.Add(AutoId);form.model.SelectedItem=AutoId;
                    form.assignments[Job.Summary]="Writer";
                    form.SetAutonomy(Autonomy.Copies);
                    form.input.Text="Създай JSON и CSV за кафе с цена 12";
                    await form.Run();
                    Console.WriteLine(string.Join(" ",handler.Calls));
                    if(form.history.Last().Plan?.Caption!="Готово")throw new Exception(Clip(form.log.Text[^Math.Min(form.log.TextLength,900)..],900));
                    var saved=form.history.Where(t=>t.Document!=null).TakeLast(2).ToArray();
                    CheckWritten(handler.Calls.Contains("Manager:parts")&&handler.Calls.Count(c=>c=="Quality:missing")==3&&handler.Calls.Contains("Quality:title")&&
                        saved.All(t=>File.ReadAllText(t.Document!).Contains("12")),"multi model planner + verified retry + two complete files");
                }finally{routineApi.Value=null;}
            }catch(Exception e){error=e;}finally{form.Close();}
        };
        Application.Run(form);if(error!=null)throw new Exception("Writing tests",error);
    }
}
