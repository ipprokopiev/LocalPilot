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
                bool approve=true;
                using var timer=new System.Windows.Forms.Timer{Interval=120};
                timer.Tick+=(_,_)=>{
                    foreach(var dialog in form.OwnedForms.OfType<Sheet>()){
                        if(dialog.Text=="Ставка на ДДС"){
                            dialog.Controls.OfType<TextBox>().Single().Text="20";
                            dialog.Controls.OfType<Button>().Single(b=>b.Text=="Продължи").PerformClick();
                        }
                        if(dialog.Controls.OfType<Button>().Any(b=>b.Text=="Запази"))
                            dialog.DialogResult=approve?DialogResult.OK:DialogResult.Cancel;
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
                var textPath=await Send("/txt текст: Здравей\nВтори","Втори");
                var newText=await Send("/doc замени ред 2: Промяна","Промяна");
                CheckWritten(File.ReadAllText(textPath).EndsWith("Втори"),"original preserved");
                form.AttachFiles([textPath]);await Send("/diff","Промяна");
                form.ClearAttachment();
                await Send("/json данни: {\"id\":1}","id");
                await Send("/doc замени „1“ с „2“","2");
                form.ClearAttachment();
                var csv=await Send("/csv данни: Име|Цена\nКафе|12","Кафе");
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
            }catch(Exception e){error=e;}finally{form.Close();}
        };
        Application.Run(form);if(error!=null)throw new Exception("Writing tests",error);
    }
}
