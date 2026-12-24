using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using ExcelDataReader;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

partial class Pilot {
    const int FileLimit=25*1024*1024;
    const string DocumentPatterns="*.pdf;*.docx;*.xlsx;*.xls;*.xlsb;*.xlsm;*.csv;*.tsv;*.pptx;*.odt;*.txt;*.md;*.json;*.xml;*.log";
    static bool IsDocument(string path)=>DocumentPatterns.Split(';').Contains("*"+Path.GetExtension(path),StringComparer.OrdinalIgnoreCase);
    sealed record Passage(string Location,string Text,bool Statistic=false);
    sealed record DocData(List<Passage> Parts,List<string> Notes);
    sealed class DocumentReader {
        readonly List<Passage> parts=[];
        readonly List<string> notes=[];
        int length;
        void Add(string location,string value,bool statistic=false){
            value=value.Trim().Replace("\0","");
            if(value.Length==0)return;
            for(int start=0;start<value.Length;){
                int n=Math.Min(1100,value.Length-start);
                if(start+n<value.Length){
                    int space=value.LastIndexOfAny([' ','\n','\t'],start+n-1,n);
                    if(space>start+500)n=space-start+1;
                    if(char.IsHighSurrogate(value[start+n-1]))n--;
                }
                length+=location.Length+n;
                if(length>2000000||parts.Count>=25000)throw new InvalidDataException("Над 2 млн. знака или 25 000 откъса. Раздели документа.");
                parts.Add(new(location,value.Substring(start,n),statistic));start+=n;
            }
        }
        public static void ValidateZip(ZipArchive zip){
            long total=0;
            if(zip.Entries.Count>5000||zip.Entries.Any(e=>e.Length>48000000||(total+=e.Length)>120000000))
                throw new InvalidDataException("Архивът е прекалено голям след разопаковане.");
        }
        static XDocument Xml(ZipArchiveEntry entry){
            using var stream=entry.Open();
            using var reader=XmlReader.Create(stream,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=24000000});
            return XDocument.Load(reader);
        }
        void Office(Stream source,string ext){
            using var zip=new ZipArchive(source,ZipArchiveMode.Read,true);
            ValidateZip(zip);
            if(ext==".pptx"){
                var slides=zip.Entries.Where(x=>Regex.IsMatch(x.FullName,@"^ppt/slides/slide[0-9]+\.xml$"))
                    .OrderBy(x=>int.Parse(x.Name[5..^4])).ToList();
                var order=zip.GetEntry("ppt/presentation.xml");
                var rel=zip.GetEntry("ppt/_rels/presentation.xml.rels");
                if(order!=null&&rel!=null){
                    var paths=Xml(rel).Descendants().Where(e=>e.Name.LocalName=="Relationship"&&(string?)e.Attribute("TargetMode")!="External")
                        .ToDictionary(e=>(string)e.Attribute("Id")!,e=>(string)e.Attribute("Target")!);
                    var ids=Xml(order).Descendants().Where(e=>e.Name.LocalName=="sldId")
                        .Select(e=>e.Attributes().First(a=>a.Name.LocalName=="id"&&a.Name.NamespaceName!="").Value);
                    slides=ids.Select(id=>zip.GetEntry(paths[id].StartsWith('/')?paths[id].TrimStart('/'):"ppt/"+paths[id])??throw new InvalidDataException()).ToList();
                }
                for(int i=0;i<slides.Count;i++)Add("слайд "+(i+1),string.Join(" ",Xml(slides[i]).Descendants().Where(x=>x.Name.LocalName=="t").Select(x=>x.Value)));
                return;
            }
            bool word=ext==".docx";
            var doc=Xml(zip.GetEntry(word?"word/document.xml":"content.xml")??throw new InvalidDataException("Невалиден текстов документ."));
            int iPara=0;
            foreach(var p in doc.Descendants().Where(e=>e.Name.LocalName=="p"||!word&&e.Name.LocalName=="h")){
                var value=word?string.Concat(p.Descendants().Where(e=>e.Name.LocalName is "t" or "tab" or "br").Select(x=>x.Name.LocalName=="t"?x.Value:" ")):p.Value;
                Add("абзац "+(++iPara),value);
            }
        }
        static string Column(int index){
            string result="";
            for(int c=index+1;c>0;c=(c-1)/26)result=(char)('A'+(c-1)%26)+result;
            return result;
        }
        void Workbook(Stream source,string ext){
            bool csv=ext is ".csv" or ".tsv";
            if(!csv&&source.ReadByte()=='P'){source.Position=0;using var zip=new ZipArchive(source,ZipArchiveMode.Read,true);ValidateZip(zip);}
            source.Position=0;
            var config=new ExcelReaderConfiguration{FallbackEncoding=Encoding.GetEncoding(1251),AutodetectSeparators=ext==".tsv"?['\t']:[',',';','\t','|'],LeaveOpen=true};
            using var reader=csv?ExcelReaderFactory.CreateCsvReader(source,config):ExcelReaderFactory.CreateReader(source,config);
            int sheets=0,scanned=0;
            do{
                if(++sheets>128)throw new InvalidDataException("Максимум 128 листа.");
                string sheet=csv?"Таблица":reader.Name;
                if(!csv&&reader.VisibleState is "hidden" or "veryhidden" or "veryHidden"){notes.Add("Пропуснат скрит лист "+sheet);continue;}
                int row=0;
                var sums=new Dictionary<int,(int n,decimal sum,decimal min,decimal max)>();
                var headers=new Dictionary<int,string>();
                while(reader.Read()){
                    row++;
                    if(reader.FieldCount>16384||(scanned+=reader.FieldCount)>3000000)throw new InvalidDataException("Над 3 млн. клетки. Раздели таблицата.");
                    var line=new StringBuilder();int start=-1,last=-1;
                    void Flush(){
                        if(start<0)return;
                        Add(sheet+"!"+Column(start)+row+(last>start?":"+Column(last)+row:""),line.ToString());
                        line.Clear();start=-1;
                    }
                    for(int i=0;i<reader.FieldCount;i++){
                        object? v=reader.GetValue(i);
                        if(v==null)continue;
                        var s=v is DateTime date?date.ToString("yyyy-MM-dd HH:mm:ss",CultureInfo.InvariantCulture):
                            Convert.ToString(v,CultureInfo.InvariantCulture)?.Trim()??"";
                        if(s=="")continue;
                        if(row==1)headers[i]=Clip(s,60);
                        var cell=Column(i)+row+"="+s;
                        if(line.Length+cell.Length>1000)Flush();
                        if(start<0)start=i;
                        last=i;line.Append(cell).Append(" | ");
                        if(!csv&&v is not (int or double or decimal or long))continue;
                        if(!decimal.TryParse(csv?s.Replace(',','.'):s,NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out decimal number))continue;
                        var a=sums.GetValueOrDefault(i,(0,0m,number,number));
                        sums[i]=(a.Item1+1,a.Item2+number,Math.Min(a.Item3,number),Math.Max(a.Item4,number));
                    }
                    Flush();
                }
                foreach(var (i,a) in sums.Where(k=>k.Value.n>1)){
                    var col=Column(i);
                    Add(sheet+"!"+col+"1:"+col+row,"Числови клетки в колона "+col+" "+headers.GetValueOrDefault(i)+
                        FormattableString.Invariant($" · брой {a.n} · сума {a.sum} · средно {Math.Round(a.sum/a.n,6)} · минимум {a.min} · максимум {a.max}. Включва всички числови редове, дори междинни сборове."),true);
                }
            }while(reader.NextResult());
            notes.Add(csv?"Десетичен разделител в сумите е точка или запетая.":"Използвам записаните стойности. Не преизчислявам формули.");
        }
        public DocData Read(Stream stream,string ext){
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            switch(ext){
                case ".pdf":
                    using(var pdf=UglyToad.PdfPig.PdfDocument.Open(stream)){
                        if(pdf.NumberOfPages>800)throw new InvalidDataException("Раздели PDF на части до 800 страници.");
                        var blank=new List<int>();
                        foreach(var page in pdf.GetPages()){
                            string text=ContentOrderTextExtractor.GetText(page);
                            if(string.IsNullOrWhiteSpace(text))blank.Add(page.Number);
                            else Add("стр. "+page.Number,text);
                        }
                        if(blank.Count>0)notes.Add("Без извлечен текст на стр. "+string.Join(", ",blank.Take(20))+(blank.Count>20?" и др.":"")+". За сканирани страници е нужно OCR.");
                    }break;
                case ".xlsx":case ".xls":case ".xlsb":case ".xlsm":case ".csv":case ".tsv":Workbook(stream,ext);break;
                case ".pptx":case ".docx":case ".odt":Office(stream,ext);break;
                default:
                    using(var copy=new MemoryStream()){
                        stream.CopyTo(copy);
                        byte[] bytes=copy.ToArray();string text;
                        try{using var reader=new StreamReader(new MemoryStream(bytes),new UTF8Encoding(false,true),true);text=reader.ReadToEnd();}
                        catch(DecoderFallbackException){text=Encoding.GetEncoding(1251).GetString(bytes);}
                        if(text.Contains('\0'))throw new InvalidDataException("Невалиден текстов файл.");
                        int number=0;
                        using var lines=new StringReader(text);
                        while(lines.ReadLine() is {} line)Add("ред "+(++number),line);
                    }break;
            }
            if(parts.Count==0)throw new InvalidDataException(ext==".pdf"?"Няма текст за четене. За сканиран PDF първо приложи OCR.":"Няма четим текст или данни.");
            return new(parts,notes);
        }
    }
}
