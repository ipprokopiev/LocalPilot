using System.Drawing.Imaging;
using PdfSharp.Drawing;

static class ScanChecks{
    [STAThread] static void Main(string[] args){
        if(args.Length==2){Pilot.ScanWorker(args[1],args[0]=="--document-write");return;}
        ApplicationConfiguration.Initialize();Pilot.TestScan();
    }
}
partial class Pilot {
    internal static void ScanWorker(string ext,bool write)=>DocumentWorker(ext,write);
    static void CheckScan(bool ok,string label){
        if(!ok)throw new Exception(label);
        Console.WriteLine("PASS "+label);
    }
    internal static void TestScan(){
        root=Directory.CreateTempSubdirectory("LP-OCR-").FullName;
        var png=Path.Combine(root,"фактура.png");
        using var bitmap=new Bitmap(1500,800);
        using(var g=Graphics.FromImage(bitmap)){
            g.Clear(Color.White);
            using var font=new Font("Arial",54,GraphicsUnit.Pixel);
            g.DrawString("Фактура за доставка\nКоличество 125 броя\nОбща сума 1500 евро\nInvoice number 75243",font,Brushes.Black,110,115);
        }
        bitmap.Save(png,ImageFormat.Png);
        var tif=Path.Combine(root,"copy.tif");bitmap.Save(tif,ImageFormat.Tiff);
        string pdf=Path.Combine(root,"mix.pdf");
        using(var doc=new PdfSharp.Pdf.PdfDocument()){
            var nativePage=doc.AddPage();
            using(var g=XGraphics.FromPdfPage(nativePage))g.DrawString("Native text 2026",new XFont("Arial",14),XBrushes.Black,40,120);
            var scanPage=doc.AddPage();
            using var img=XImage.FromFile(png);
            using(var g=XGraphics.FromPdfPage(scanPage))g.DrawImage(img,10,50,570,304);
            doc.Save(pdf);
        }
        using var form=new Pilot();Exception? error=null;
        form.Shown+=async(_,_)=>{
            try{
                await Task.Delay(1700);form.detect.Stop();form.resourceClock.Stop();
                form.ClearChat();form.save.Checked=false;
                var ct=CancellationToken.None;
                var result=await ExtractDocument(png,ct);
                Console.WriteLine(result.Parts[0].Text);
                CheckScan(result.Parts[0].Text.Contains("Количество")&&result.Parts[0].Text.Contains("125")&&result.Parts[0].Text.Contains("75243"),"Bulgarian and English scan");
                CheckScan((await ExtractDocument(tif,ct)).Parts[0].Text.Contains("1500"),"TIFF");
                var rotated=Path.Combine(root,"turned.jpg");
                using(var turned=(Bitmap)bitmap.Clone()){
                    turned.RotateFlip(RotateFlipType.Rotate90FlipNone);turned.Save(rotated,ImageFormat.Jpeg);
                }
                var rotation=await ExtractDocument(rotated,ct);
                Console.WriteLine(rotation.Parts[0].Text);
                CheckScan(rotation.Parts[0].Text.Contains("Количество")&&rotation.Parts[0].Text.Contains("1500"),"rotated JPEG");
                var mixed=await ExtractDocument(pdf,ct);
                foreach(var p in mixed.Parts)Console.WriteLine(p.Location+" "+p.Text);
                CheckScan(mixed.Parts.Count==2&&mixed.Parts[0].Location=="стр. 1"&&mixed.Parts[0].Text.Contains("Native")&&mixed.Parts[1].Location=="стр. 2 · OCR"&&mixed.Parts[1].Text.Contains("1500"),"mixed PDF uses OCR on scan only");
                form.AttachFiles([pdf]);form.input.Text="/find 1500";await form.Run();
                CheckScan(form.history.Last().content.Contains("стр. 2 · OCR"),"find inside scanned page");
                form.ClearDocuments();
                var clip=new DataObject();clip.SetData(DataFormats.Bitmap,bitmap);
                form.PastePicture(new KeyEventArgs(Keys.Control|Keys.V),()=>clip);
                CheckScan(form.scanButton.Visible,"scan button");
                form.input.Text="/ocr";await form.Run();
                CheckScan(form.photo==null&&form.documents.Single().Data!=null&&form.history.Last().content.Contains("Количество"),"clipboard to copyable text");
                using var timer=new System.Windows.Forms.Timer{Interval=150};
                timer.Tick+=(_,_)=>{foreach(var d in form.OwnedForms.OfType<Sheet>())if(d.Controls.OfType<Button>().Any(b=>b.Text=="Запази"))d.DialogResult=DialogResult.OK;};
                timer.Start();
                form.input.Text="/ocr word";await form.Run();
                var target=form.history.Last().Document??throw new Exception(form.log.Text);
                CheckScan((await ExtractDocument(target,ct)).Parts.Any(p=>p.Text.Contains("1500")),"editable Word output");
            }catch(Exception e){error=e;}finally{form.Close();}
        };
        Application.Run(form);if(error!=null)throw new Exception("OCR tests",error);
    }
}
