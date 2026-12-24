using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using UglyToad.PdfPig.Writer;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Content;

static class DocumentChecks {
    [STAThread] static void Main(string[] args){
        if(args is ["--document-read",var ext]){Pilot.ReadForTest(ext);return;}
        ApplicationConfiguration.Initialize();
        Pilot.DocChecks();
    }
}
partial class Pilot {
    internal static void ReadForTest(string ext)=>DocumentWorker(ext);
    static void CheckDoc(bool value,string label){
        if(!value)throw new Exception(label);
        Console.WriteLine("PASS "+label);
    }
    static string OfficeDoc(string name,params (string path,string xml)[] files){
        string path=Path.Combine(root,name);
        using var zip=ZipFile.Open(path,ZipArchiveMode.Create);
        foreach(var file in files){
            using var writer=new StreamWriter(zip.CreateEntry(file.path).Open());
            writer.Write(file.xml);
        }
        return path;
    }
    sealed class DocumentModel:HttpMessageHandler {
        public int Calls;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct){
            var o=JsonNode.Parse(await req.Content!.ReadAsStringAsync(ct))!;
            var text=o["messages"]![1]!["content"]!.GetValue<string>();
            CheckDoc(text.Contains("Oranges")&&text.Contains("сума 42")&&!text.Contains(root)&&o["tools"]==null&&o["format"]==null,"documents isolated from tool actions");
            Calls++;
            return new(){Content=new StringContent(JsonSerializer.Serialize(new{message=new{content="Отговор [факт от номер 6] [999]"},done=true})+"\n")};
        }
    }
    internal static void DocChecks(){
        root=Directory.CreateTempSubdirectory("LP-docs-").FullName;
        using var form=new Pilot();
        Exception? error=null;
        form.Shown+=async(_,_)=>{
            try{
                await Task.Delay(2800);
                form.detect.Stop();form.resourceClock.Stop();
                form.ClearChat();form.save.Checked=false;
                var pdf=Path.Combine(root,"Offer.pdf");
                using(var b=new PdfDocumentBuilder()){
                    var font=b.AddStandard14Font(Standard14Font.Helvetica);
                    b.AddPage(PageSize.A4).AddText("Oranges cost 12 EUR.",12,new PdfPoint(20,700),font);
                    b.AddPage(PageSize.A4).AddText("Delivery on Friday.",12,new PdfPoint(20,700),font);
                    b.AddPage(PageSize.A4);
                    File.WriteAllBytes(pdf,b.Build());
                }
                var word=OfficeDoc("Договор.docx",("word/document.xml","""<w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body><w:p><w:r><w:t>Дого</w:t></w:r><w:r><w:t>вор</w:t></w:r></w:p><w:tbl><w:tr><w:tc><w:p><w:r><w:t>Петък</w:t></w:r></w:p></w:tc></w:tr></w:tbl></w:body></w:document>"""));
                var xls=OfficeDoc("Sales.xlsx",
                    ("[Content_Types].xml","""<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/></Types>"""),
                    ("_rels/.rels","""<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>"""),
                    ("xl/workbook.xml","""<workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="Продажби" sheetId="1" r:id="rId1"/></sheets></workbook>"""),
                    ("xl/_rels/workbook.xml.rels","""<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/></Relationships>"""),
                    ("xl/worksheets/sheet1.xml","""<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData><row r="1"><c r="B1" t="inlineStr"><is><t>Сума</t></is></c></row><row r="2"><c r="B2"><v>12</v></c></row><row r="3"><c r="B3"><f>15+15</f><v>30</v></c></row></sheetData></worksheet>"""));
                var slides=OfficeDoc("Demo.pptx",("ppt/slides/slide1.xml","""<a:p xmlns:a="urn:a"><a:t>Доклад</a:t></a:p>"""));
                var odt=OfficeDoc("Note.odt",("content.xml","""<text:p xmlns:text="urn:test">Новина</text:p>"""));
                var csv=Path.Combine(root,"test.csv");
                File.WriteAllText(csv,"име;цена\n\"A; B\";2,25\nC;1,75",new UTF8Encoding(true));
                var ct=CancellationToken.None;
                var p=await ExtractDocument(pdf,ct);
                CheckDoc(p.Parts.Count==2&&p.Parts[1].Location=="стр. 2"&&p.Notes.Any(s=>s.Contains("OCR")),"PDF with partial scan");
                var w=await ExtractDocument(word,ct);
                CheckDoc(w.Parts[0].Text=="Договор"&&w.Parts[1].Text=="Петък","Word runs and table");
                var t=await ExtractDocument(xls,ct);
                CheckDoc(t.Parts.Any(x=>x.Text.Contains("сума 42")&&x.Location=="Продажби!B1:B3"),"workbook formula cache and totals");
                List<Evidence> sample=[new(1,"Offer.pdf",p.Parts[0]),new(2,"Sales.xlsx",t.Parts.Last())];
                CheckDoc(CurrencyCheck(sample,"42 EUR [2].").StartsWith("Внимание")&&!CurrencyCheck(sample,"12 евро [1].").StartsWith("Внимание"),"cross-document currency warning");
                var longText=Path.Combine(root,"long.txt");
                File.WriteAllLines(longText,Enumerable.Range(1,3000).Select(i=>i==2405?"Запис МАГНОЛИЯ":"Стандартен ред "+i));
                var entry=new AttachedDoc(longText){Data=await ExtractDocument(longText,ct)};
                CheckDoc(SelectPassages([entry],"Къде е магнолия?",null,ct).Any(e=>e.Part.Location=="ред 2405"),"late relevant text");
                CheckDoc((await ExtractDocument(slides,ct)).Parts.Single().Text=="Доклад","slides");
                CheckDoc((await ExtractDocument(odt,ct)).Parts.Single().Text=="Новина","ODT");
                CheckDoc((await ExtractDocument(csv,ct)).Parts.Last().Text.Contains("сума 4"),"CSV quoted delimiter and decimals");
                var bad=OfficeDoc("bad.docx",("word/document.xml","""<!DOCTYPE x [<!ENTITY x SYSTEM "file:///nonexistent">]><x>&x;</x>"""));
                try{await ExtractDocument(bad,ct);throw new Exception("DTD accepted");}catch(InvalidDataException){CheckDoc(true,"reject XML entities");}
                var data=new DataObject();data.SetData(DataFormats.FileDrop,new[]{pdf,xls});
                var key=new KeyEventArgs(Keys.Control|Keys.V);
                form.PastePicture(key,()=>data);
                CheckDoc(key.SuppressKeyPress&&form.documents.Count==2&&form.documentStrip.Visible&&form.documentStrip.Bottom<=form.input.Top,"Ctrl+V and layout");
                form.input.Text="/find Friday";await form.Run();
                CheckDoc(form.history.Last().content.Contains("стр. 2"),"offline search and page");
                form.input.Text="/stats";await form.Run();
                CheckDoc(form.history.Last().content.Contains("сума 42"),"offline table stats");
                var mock=new DocumentModel();
                if(Environment.GetEnvironmentVariable("LP_TEST_MODEL") is string model){
                    form.model.SelectedItem=model;
                    CheckDoc(form.Pick(Job.Summary)==model,"real model selected");
                }else{
                    api=new HttpClient(mock){BaseAddress=api.BaseAddress};
                    form.profiles=[new("local-test","","2B",["completion"])];
                    form.model.Items.Add("local-test");form.model.SelectedItem="local-test";
                }
                form.input.Text="Каква е общата сума на продажбите и кога е доставката?";await form.Run();
                Console.WriteLine(form.history.Last().content);
                if(Environment.GetEnvironmentVariable("LP_TEST_MODEL")==null){
                    CheckDoc(mock.Calls==1&&form.history.Last().content.Contains("непотвърден източник")&&form.history.Last().content.Contains("[6] Sales.xlsx"),"normalized and out-of-range citations");
                    form.input.Text="/exe направи програма";await form.Run();
                    CheckDoc(mock.Calls==2,"no execution from document mode");
                }
                form.ClearChat();
                CheckDoc(!form.documentStrip.Visible&&form.documents.Count==0,"clear attachments on new chat");
            }catch(Exception e){error=e;}finally{form.Close();}
        };
        Application.Run(form);
        if(error!=null)throw new Exception("Document tests",error);
    }
}
