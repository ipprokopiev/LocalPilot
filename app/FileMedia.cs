using System.Drawing.Imaging;
using System.Text.RegularExpressions;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

partial class Pilot {
    static byte[] ChartPng(List<string[]> rows){
        if(rows.Count is <2 or >31||rows[0].Length!=2||rows.Any(r=>r.Any(string.IsNullOrWhiteSpace)))
            throw BadChange("За /chart избери заглавен ред и до 30 запълнени реда с име и неотрицателно число.");
        decimal Value(string s)=>decimal.TryParse(s.Replace(',','.'),System.Globalization.NumberStyles.AllowDecimalPoint,
            System.Globalization.CultureInfo.InvariantCulture,out var number)?number:throw BadChange("Очаквам неотрицателно число във втората колона.");
        var values=rows.Skip(1).Select(r=>Value(r[1])).ToArray();
        decimal max=values.Max();
        using var bitmap=new Bitmap(1400,144+values.Length*68);
        using var g=Graphics.FromImage(bitmap);
        using var heading=new Font("Segoe UI",30,FontStyle.Bold,GraphicsUnit.Pixel);
        using var label=new Font("Segoe UI",22,FontStyle.Regular,GraphicsUnit.Pixel);
        using var ink=new SolidBrush(Color.FromArgb(22,39,66));
        using var accent=new SolidBrush(Color.FromArgb(0,125,124));
        using var track=new SolidBrush(Color.FromArgb(234,241,247));
        g.Clear(Color.White);g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        string title=rows[0][1]+" по "+rows[0][0];
        if(g.MeasureString(title,heading).Width>1300)throw BadChange("Съкрати заглавията на колоните.");
        g.DrawString(title,heading,ink,48,30);
        for(int i=0;i<values.Length;i++){
            int y=104+i*68;
            var row=rows[i+1];
            if(row.Any(t=>t.Contains('\n'))||g.MeasureString(row[0],label).Width>330||g.MeasureString(row[1],label).Width>185)
                throw BadChange($"Съкрати текста на ред {i+2}, за да се вижда в диаграмата.");
            g.DrawString(row[0],label,ink,48,y);
            g.FillRectangle(track,392,y+4,760,25);
            if(max>0)g.FillRectangle(accent,392,y+4,(float)(values[i]/max)*760,25);
            g.DrawString(row[1],label,ink,1176,y);
        }
        using var output=new MemoryStream();bitmap.Save(output,ImageFormat.Png);return output.ToArray();
    }
    static byte[] FinishPdf(PdfDocument doc){
        using var output=new MemoryStream();
        int expected=doc.PageCount;
        doc.Save(output,false);
        output.Position=0;
        using var check=PdfReader.Open(output,PdfDocumentOpenMode.Import);
        if(check.PageCount!=expected)throw BadChange("Броят на страниците не съвпада.");
        return output.ToArray();
    }
    static byte[] CombinePages(FilePart[] files,string? range){
        using var doc=new PdfDocument();
        foreach(var f in files){
            using var stream=new MemoryStream(f.Data);
            using var input=PdfReader.Open(stream,PdfDocumentOpenMode.Import);
            if(input.SecuritySettings.IsEncrypted||input.Internals.Catalog.Elements.ContainsKey("/Perms"))
                throw BadChange("Избери незащитен PDF без подпис.");
            var seen=new HashSet<int>();
            foreach(string part in (range??"1-"+input.PageCount).Split(',',StringSplitOptions.TrimEntries)){
                if(!Regex.IsMatch(part,@"^[1-9]\d{0,5}(-[1-9]\d{0,5})?$"))throw BadChange("Пример за страници • /pages 1-3,5");
                var bounds=part.Split('-');
                int from=int.Parse(bounds[0]),to=int.Parse(bounds[^1]);
                if(from>to||to>input.PageCount)throw BadChange("Невалиден диапазон. Страници • "+input.PageCount);
                for(int n=from;n<=to;n++){
                    if(!seen.Add(n)||doc.PageCount>=500)throw BadChange("Избери до 500 страници без повторение.");
                    doc.AddPage(input.Pages[n-1]);
                }
            }
        }
        return FinishPdf(doc);
    }
    static byte[] PhotosPdf(FilePart[] files){
        using var doc=new PdfDocument();
        foreach(var f in files){
            using var source=new MemoryStream(TransformPhoto(f.Data,new("convert","",""),".png"));
            using var image=XImage.FromStream(source);
            var page=doc.AddPage();page.Size=PdfSharp.PageSize.A4;
            if(image.PixelWidth>image.PixelHeight)page.Orientation=PdfSharp.PageOrientation.Landscape;
            using var canvas=XGraphics.FromPdfPage(page);
            double w=page.Width.Point,h=page.Height.Point;
            double scale=Math.Min((w-40)/image.PixelWidth,(h-40)/image.PixelHeight);
            double x=image.PixelWidth*scale,y=image.PixelHeight*scale;
            canvas.DrawImage(image,(w-x)/2,(h-y)/2,x,y);
        }
        return FinishPdf(doc);
    }
    static byte[] TransformPhoto(byte[] data,DocChange tool,string ext){
        using var stream=new MemoryStream(data);
        using var source=Image.FromStream(stream);
        int width=source.Width,height=source.Height;
        if((long)width*height>20000000||source.FrameDimensionsList.Any(id=>source.GetFrameCount(new FrameDimension(id))>1))
            throw BadChange("Избери единично изображение до 20 мегапиксела.");
        var rect=new Rectangle(0,0,width,height);
        if(tool.at is "resize" or "crop"){
            string[] items=Regex.Split(tool.text.Trim(),@"[ xхXХ×,]+");
            if(items.Length!=(tool.at=="resize"?2:4)||items.Any(s=>!int.TryParse(s,out int n)||n is <0 or >32000))
                throw BadChange("Пример • /resize 800x600 или /crop 0 0 300 200");
            int[] p=Array.ConvertAll(items,int.Parse);
            if(p[^1]==0||p[^2]==0)throw BadChange("Размерите трябва да са положителни.");
            if(tool.at=="resize"){
                double k=Math.Min((double)p[0]/width,(double)p[1]/height);
                width=Math.Max(1,(int)Math.Round(width*k));height=Math.Max(1,(int)Math.Round(height*k));
            }else{
                var crop=new Rectangle(p[0],p[1],p[2],p[3]);
                if(!rect.Contains(crop))throw BadChange($"Изрязването излиза извън снимката {width}×{height}.");
                rect=crop;width=crop.Width;height=crop.Height;
            }
        }
        if((long)width*height>20000000)throw BadChange("Резултатът надхвърля 20 мегапиксела.");
        using var result=new Bitmap(width,height);
        using(var g=Graphics.FromImage(result)){
            if(ext!=".png")g.Clear(Color.White);
            g.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.DrawImage(source,new Rectangle(0,0,width,height),rect,GraphicsUnit.Pixel);
        }
        if(tool.at=="rotate")result.RotateFlip(tool.text.TrimEnd('°') switch{
            "90"=>RotateFlipType.Rotate90FlipNone,"180"=>RotateFlipType.Rotate180FlipNone,"270"=>RotateFlipType.Rotate270FlipNone,
            _=>throw BadChange("Посочи 90, 180 или 270 градуса.")});
        using var output=new MemoryStream();
        result.Save(output,ext switch{".jpg"=>ImageFormat.Jpeg,".bmp"=>ImageFormat.Bmp,_=>ImageFormat.Png});
        return output.ToArray();
    }
}
