using S=DocumentFormat.OpenXml.Spreadsheet;

partial class Pilot {
    // All layout work runs in the document worker, without starting Office or loading external links.
    static int[] WordWidths(List<string[]> rows){
        int n=rows[0].Length;
        using var bitmap=new Bitmap(1,1);
        using var g=Graphics.FromImage(bitmap);
        using var font=new Font("Calibri",11,FontStyle.Bold);
        var desired=new double[n];
        foreach(var row in rows.Take(100))for(int i=0;i<n;i++)
            desired[i]=Math.Max(desired[i],Math.Clamp(g.MeasureString(Clip(row[i],80),font).Width*1440/g.DpiX+320,650,4600));
        double total=desired.Sum();
        int reserve=Math.Min(850,4600/n);
        var result=desired.Select(w=>reserve+(int)((9200-reserve*n)*w/total)).ToArray();
        result[0]+=9200-result.Sum();
        return result;
    }
    static int FitSlide(string text,int points,bool bold,double width,double height){
        using var bitmap=new Bitmap(1,1);
        using var g=Graphics.FromImage(bitmap);
        var lines=text.ReplaceLineEndings("\n").Split('\n');
        for(int p=points;p>=12;p--){
            using var font=new Font("Calibri",p,bold?FontStyle.Bold:FontStyle.Regular);
            int pixels=Math.Max(1,(int)((width/12700-16)*g.DpiX/72));
            double used=lines.Sum(line=>g.MeasureString(line==""?" ":line,font,pixels).Height*72/g.DpiY+8);
            if(used<=height/12700-6)return p;
        }
        throw BadChange("Текстът излиза от полето на слайда. Съкрати го или го раздели.");
    }
    static void FitSheet(S.Worksheet ws){
        var cols=ws.GetFirstChild<S.Columns>();
        if(cols==null)return;
        using var image=new Bitmap(1,1);
        using var g=Graphics.FromImage(image);
        using var font=new Font("Calibri",11,FontStyle.Bold);
        var widths=new SortedDictionary<int,double>();
        foreach(var cell in ws.Descendants<S.Cell>().Take(5000)){
            int col=ColumnNumber(cell.CellReference!.Value!);
            var text=cell.InlineString?.InnerText??cell.CellValue?.Text??"";
            var size=Math.Clamp(g.MeasureString(Clip(text,120),font).Width/g.MeasureString("0000000000",font).Width*10+3,14,90);
            widths[col]=Math.Max(size,widths.GetValueOrDefault(col));
        }
        if(widths.Count==0)return;
        cols.RemoveAllChildren();
        foreach(var (i,width) in widths)cols.Append(new S.Column{Min=(uint)i,Max=(uint)i,Width=Math.Ceiling(width),CustomWidth=true});
    }
    static void InspectPdf(byte[] bytes){
        using var pdf=UglyToad.PdfPig.PdfDocument.Open(bytes);
        if(pdf.NumberOfPages==0)throw BadChange("Празен PDF.");
        using var renderer=new ScanPdf(bytes);
        foreach(int n in new[]{1,(pdf.NumberOfPages+1)/2,pdf.NumberOfPages}.Distinct()){
            var page=pdf.GetPage(n);
            using var bitmap=renderer.Render(n,page.Width,page.Height);
            using var small=new Bitmap(bitmap,480,680);
            bool ink=false;
            for(int y=44;y<small.Height;y++)for(int x=0;x<small.Width;x++){
                var pixel=small.GetPixel(x,y);
                if(pixel.R+pixel.G+pixel.B>720)continue;
                if(x<3||x>=small.Width-3||y>=small.Height-3)throw BadChange("Текст до края на PDF страница "+n+". Провери полетата.");
                ink=true;
            }
            if(!ink)throw BadChange("Липсва видимо съдържание на PDF страница "+n+".");
        }
    }
}
