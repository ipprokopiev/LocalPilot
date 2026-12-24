using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using PdfSharp.Drawing;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

partial class Pilot {
    static void WritePdf(MemoryStream output,byte[]? source,DocPlan plan){
        using var input=new MemoryStream(source??[]);
        using var pdf=source==null?new PdfDocument():PdfReader.Open(input,PdfDocumentOpenMode.Modify);
        if(pdf.SecuritySettings.IsEncrypted||pdf.Internals.Catalog.Elements.ContainsKey("/Perms"))
            throw BadChange("Избери незащитен PDF без подпис.");
        var options=new XPdfFontOptions(PdfFontEncoding.Unicode);
        var title=new XFont("Arial",22,XFontStyleEx.Bold,options);
        var body=new XFont("Arial",12,XFontStyleEx.Regular,options);
        void Insert(int index,string heading,string text){
            XGraphics? canvas=null;
            double y=0;
            void Next(){
                if(pdf.PageCount>500)throw BadChange("Твърде много страници.");
                canvas?.Dispose();
                var page=pdf.InsertPage(index++);page.Size=PdfSharp.PageSize.A4;
                canvas=XGraphics.FromPdfPage(page);
                canvas.DrawLine(new XPen(XColor.FromArgb(0,121,112),3),46,42,110,42);
                y=85;
            }
            void Paragraph(string paragraph,XFont font,double spacing){
                void Line(string line){
                    if(y>790)Next();
                    canvas!.DrawString(line,font,XBrushes.MidnightBlue,46,y);
                    y+=spacing;
                }
                string current="";
                foreach(string token in paragraph.Split(' ',StringSplitOptions.RemoveEmptyEntries)){
                    string candidate=current.Length==0?token:current+" "+token;
                    if(canvas!.MeasureString(candidate,font).Width<=500){current=candidate;continue;}
                    if(current.Length>0)Line(current);
                    current="";
                    foreach(var rune in token.EnumerateRunes()){
                        if(canvas.MeasureString(current+rune,font).Width>500){Line(current);current="";}
                        current+=rune;
                    }
                }
                if(current.Length>0)Line(current);
                y+=9;
            }
            try{
                Next();
                if(heading.Length>0)Paragraph(heading.ReplaceLineEndings(" "),title,31);
                foreach(var line in text.ReplaceLineEndings("\n").Split('\n'))Paragraph(line.Replace("\t","    "),body,18);
            }finally{canvas?.Dispose();}
        }
        if(plan.changes.Any(c=>c.op=="replace")){
            if(source==null||plan.changes.Any(c=>c.op!="replace"||c.at.Length==0))
                throw BadChange("Изпрати замените в PDF отделно от другите действия.");
            using var original=UglyToad.PdfPig.PdfDocument.Open(source);
            var hits=new int[plan.changes.Count];
            for(int i=pdf.PageCount-1;i>=0;i--){
                string before=ContentOrderTextExtractor.GetText(original.GetPage(i+1)),after=before;
                for(int j=0;j<hits.Length;j++){
                    var edit=plan.changes[j];
                    if(!after.Contains(edit.at,StringComparison.Ordinal))continue;
                    hits[j]++;after=after.Replace(edit.at,edit.text,StringComparison.Ordinal);
                    if(after.Length>250000)throw BadChange("Твърде дълъг текст.");
                }
                if(after==before)continue;
                pdf.Pages.RemoveAt(i);Insert(i,"",after);
            }
            for(int j=0;j<hits.Length;j++)CheckReplacement(hits[j],plan.changes[j]);
        }else foreach(var edit in plan.changes){
            if(edit.op=="page"){
                Insert(pdf.PageCount,pdf.PageCount==0&&edit.at==""?plan.title:edit.at,edit.text);continue;
            }
            int i=PartNumber(edit.at,pdf.PageCount);
            switch(edit.op){
                case "delete" when pdf.PageCount>1: pdf.Pages.RemoveAt(i);break;
                case "rewrite": pdf.Pages.RemoveAt(i);Insert(i,"",edit.text);break;
                case "rotate" when edit.text is "90" or "180" or "270":
                    pdf.Pages[i].Rotate=(pdf.Pages[i].Rotate+int.Parse(edit.text))%360;break;
                default:throw BadChange("Невалидна операция за PDF или премахване на последната страница.");
            }
        }
        int expected=pdf.PageCount;
        pdf.Save(output,false);
        using var check=UglyToad.PdfPig.PdfDocument.Open(output.ToArray());
        if(check.NumberOfPages!=expected||check.NumberOfPages<1)throw BadChange("Неуспешна проверка на PDF.");
        foreach(var page in check.GetPages())_=page.Width;
    }
}
