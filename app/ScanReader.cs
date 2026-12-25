using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using TesseractOCR.Enums;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

partial class Pilot {
    const string ScanPatterns="*.jpg;*.jpeg;*.png;*.tif;*.tiff;*.bmp";
    static bool ScanImage(string path)=>ScanPatterns.Split(';').Contains("*"+Path.GetExtension(path),StringComparer.OrdinalIgnoreCase);
    // PDFium holds the input pointer until the document closes. Only the reader process renders scans.
    sealed class ScanPdf:IDisposable {
        [DllImport("pdfium")] static extern void FPDF_InitLibrary();
        [DllImport("pdfium")] static extern void FPDF_DestroyLibrary();
        [DllImport("pdfium")] static extern IntPtr FPDF_LoadMemDocument(IntPtr bytes,int length,IntPtr password);
        [DllImport("pdfium")] static extern void FPDF_CloseDocument(IntPtr doc);
        [DllImport("pdfium")] static extern IntPtr FPDF_LoadPage(IntPtr doc,int index);
        [DllImport("pdfium")] static extern void FPDF_ClosePage(IntPtr page);
        [DllImport("pdfium")] static extern IntPtr FPDFBitmap_CreateEx(int width,int height,int format,IntPtr pixels,int stride);
        [DllImport("pdfium")] static extern void FPDFBitmap_Destroy(IntPtr bitmap);
        [DllImport("pdfium")] static extern void FPDF_RenderPageBitmap(IntPtr bitmap,IntPtr page,int x,int y,int width,int height,int rotate,int flags);
        GCHandle memory;
        IntPtr doc;
        public ScanPdf(byte[] bytes){
            FPDF_InitLibrary();
            try{
                memory=GCHandle.Alloc(bytes,GCHandleType.Pinned);
                doc=FPDF_LoadMemDocument(memory.AddrOfPinnedObject(),bytes.Length,IntPtr.Zero);
                if(doc==IntPtr.Zero)throw BadChange("Не мога да отворя сканирания PDF.");
            }catch{Dispose();throw;}
        }
        public Bitmap Render(int number,double width,double height){
            if(!double.IsFinite(width+height)||width<=0||height<=0)throw BadChange("Невалиден размер на страница.");
            double ratio=Math.Min(260d/72,3200/Math.Max(width,height));
            int w=Math.Max(1,(int)(width*ratio)),h=Math.Max(1,(int)(height*ratio));
            var bitmap=new Bitmap(w,h,PixelFormat.Format32bppRgb);
            try{
                using(var g=Graphics.FromImage(bitmap))g.Clear(Color.White);
                var page=FPDF_LoadPage(doc,number-1);
                if(page==IntPtr.Zero)throw BadChange("Не мога да прочета страница "+number+".");
                try{
                    var pixels=bitmap.LockBits(new Rectangle(0,0,w,h),ImageLockMode.ReadWrite,PixelFormat.Format32bppRgb);
                    try{
                        var view=FPDFBitmap_CreateEx(w,h,3,pixels.Scan0,pixels.Stride);
                        if(view==IntPtr.Zero)throw BadChange("Няма достатъчно памет за OCR.");
                        try{FPDF_RenderPageBitmap(view,page,0,0,w,h,0,1);}
                        finally{FPDFBitmap_Destroy(view);}
                    }finally{bitmap.UnlockBits(pixels);}
                }finally{FPDF_ClosePage(page);}
                return bitmap;
            }catch{bitmap.Dispose();throw;}
        }
        public void Dispose(){
            if(doc!=IntPtr.Zero)FPDF_CloseDocument(doc);
            if(memory.IsAllocated)memory.Free();
            FPDF_DestroyLibrary();
        }
    }
    sealed class ScanEngine:IDisposable {
        readonly TesseractOCR.Engine engine;
        public ScanEngine(){
            try{engine=new(Path.Combine(AppContext.BaseDirectory,"tessdata"),"bul+eng",EngineMode.LstmOnly);}
            catch(Exception e){throw new InvalidDataException("Не успях да заредя OCR. Пусни инсталатора и провери Microsoft Visual C++ x64 и езиковите данни.",e);}
        }
        public (string Text,double Confidence) Read(Bitmap bitmap){
            string best="";double score=-1,confidence=0;
            for(int i=0;i<4;i++){
                if(i!=0)bitmap.RotateFlip(RotateFlipType.Rotate90FlipNone);
                using var buffer=new MemoryStream();
                bitmap.Save(buffer,System.Drawing.Imaging.ImageFormat.Png);
                using var pix=TesseractOCR.Pix.Image.LoadFromMemory(buffer.ToArray());
                using var page=engine.Process(pix,i==0?PageSegMode.Auto:PageSegMode.SparseText);
                string text=page.Text.Trim();
                int count=text.Count(char.IsLetterOrDigit);
                if(count==0)continue;
                double quality=100*page.MeanConfidence;
                double candidate=quality*Math.Min(1,Math.Sqrt(count/8.0));
                if(candidate>score){score=candidate;best=text;confidence=quality;}
                if(quality>=70&&count>=6)break;
            }
            return(best,confidence);
        }
        public void Dispose()=>engine.Dispose();
    }
    sealed partial class DocumentReader {
        readonly Action<int,int>? scanProgress;
        public DocumentReader(Action<int,int>? progress=null){scanProgress=progress;}
        void ReadScans(Stream source,bool pdf){
            ScanPdf? raster=null;
            ScanEngine? engine=null;
            List<int> scanned=[],blank=[],uncertain=[];
            void Recognize(Bitmap bitmap,int n,string native=""){
                var (text,confidence)=(engine??=new ScanEngine()).Read(bitmap);
                if(text.Length==0){
                    if(string.IsNullOrWhiteSpace(native))blank.Add(n);
                    else Add("стр. "+n,native);
                    return;
                }
                scanned.Add(n);
                if(confidence<65)uncertain.Add(n);
                Add("стр. "+n+" · OCR",text);
            }
            try{
                if(pdf){
                    using var document=UglyToad.PdfPig.PdfDocument.Open(source);
                    if(document.NumberOfPages>800)throw BadChange("Раздели PDF на части до 800 страници.");
                    foreach(var page in document.GetPages()){
                        string text=ContentOrderTextExtractor.GetText(page).Trim();
                        bool imageOnly=text.Length==0;
                        bool scan=page.NumberOfImages>0&&(imageOnly||text.Length<100&&page.GetImages().Any(i=>
                            i.BoundingBox.Width*i.BoundingBox.Height>=page.Width*page.Height*.45));
                        if(!scan){
                            if(imageOnly)blank.Add(page.Number);
                            else Add("стр. "+page.Number,text);
                            continue;
                        }
                        scanProgress?.Invoke(page.Number,document.NumberOfPages);
                        if(raster==null){
                            long old=source.Position;
                            source.Position=0;var bytes=new byte[source.Length];source.ReadExactly(bytes);source.Position=old;
                            raster=new ScanPdf(bytes);
                        }
                        using var bitmap=raster.Render(page.Number,page.Width,page.Height);
                        Recognize(bitmap,page.Number,text);
                    }
                }else{
                    using var image=Image.FromStream(source);
                    bool multi=image.FrameDimensionsList.Contains(FrameDimension.Page.Guid);
                    int count=multi?image.GetFrameCount(FrameDimension.Page):1;
                    if(count>200)throw BadChange("Раздели TIFF на части до 200 страници.");
                    for(int i=0;i<count;i++){
                        if(multi)image.SelectActiveFrame(FrameDimension.Page,i);
                        if((long)image.Width*image.Height>48000000)throw BadChange("Избери снимка с до 48 мегапиксела.");
                        scanProgress?.Invoke(i+1,count);
                        double factor=Math.Min(1,3200d/Math.Max(image.Width,image.Height));
                        using var bitmap=new Bitmap(Math.Max(1,(int)(image.Width*factor)),Math.Max(1,(int)(image.Height*factor)),PixelFormat.Format24bppRgb);
                        using(var g=Graphics.FromImage(bitmap)){
                            g.Clear(Color.White);
                            g.DrawImage(image,0,0,bitmap.Width,bitmap.Height);
                        }
                        Recognize(bitmap,i+1);
                    }
                }
            }finally{engine?.Dispose();raster?.Dispose();}
            static string Numbers(List<int> list)=>string.Join(", ",list.Take(30))+(list.Count>30?" и др.":"");
            if(scanned.Count>0)notes.Add("OCR · стр. "+Numbers(scanned)+". Провери сумите, датите и имената спрямо оригинала.");
            if(uncertain.Count>0)notes.Add("Ниска увереност на OCR · стр. "+Numbers(uncertain)+".");
            if(blank.Count>0)notes.Add("Без четим текст след проверка за OCR · стр. "+Numbers(blank)+".");
        }
    }
}
