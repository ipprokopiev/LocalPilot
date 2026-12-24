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
        if(file.EndsWith(".pdf"))return;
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
        root=Directory.CreateTempSubdirectory("LP-write-").FullName;
        using var form=new Pilot();Exception? error=null;
        form.Shown+=async(_,_)=>{
            try{
                await Task.Delay(2600);form.detect.Stop();form.resourceClock.Stop();
                form.ClearChat();form.save.Checked=false;
                bool approve=true;
                using var timer=new System.Windows.Forms.Timer{Interval=120};
                timer.Tick+=(_,_)=>{
                    foreach(var dialog in form.OwnedForms.OfType<Sheet>())
                        if(dialog.Controls.OfType<Button>().Any(b=>b.Text=="Запази"))
                            dialog.DialogResult=approve?DialogResult.OK:DialogResult.Cancel;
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
                    await Send("Създай Word документ за София с един кратък абзац. Включи думата София.","София");
                }
            }catch(Exception e){error=e;}finally{form.Close();}
        };
        Application.Run(form);if(error!=null)throw new Exception("Writing tests",error);
    }
}
