using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.IO.Compression;
using System.Xml.Linq;
using System.Net;
using Microsoft.Web.WebView2.Core;

partial class Pilot {
    Panel? filePane;
    static string FileDigest(string path){
        using var s=File.OpenRead(path);
        if(s.Length>FileLimit)throw BadChange("Файлът е над 25 MB.");
        return Convert.ToHexString(SHA256.HashData(s));
    }
    sealed record FileRevision(string Name,string Hash,DateTime Created){
        public override string ToString()=>Created.ToString("dd.MM.yyyy HH:mm:ss")+" · "+Name;
    }
    static string RevisionRoot=>Path.Combine(root,"FileVersions");
    static string RevisionIndex(string path)=>Path.Combine(RevisionRoot,Path.GetFileName(path)+".json");
    static List<FileRevision> FileVersions(string path){
        if(!WrittenFile(path)||Linked(path))throw BadChange("Невалиден файл.");
        var index=RevisionIndex(path);
        if(File.Exists(index)&&!Linked(index)){
            var list=JsonSerializer.Deserialize<List<FileRevision>>(File.ReadAllText(index))??[];
            if(list.Count>0&&list[0].Name==Path.GetFileName(path)&&list.All(v=>v.Name==Path.GetFileName(v.Name)&&Path.GetExtension(v.Name)==Path.GetExtension(path)))return list;
        }
        return [new(Path.GetFileName(path),FileDigest(path),File.GetLastWriteTime(path))];
    }
    static void TrackFileVersion(string path,string? previous,byte[] bytes){
        Directory.CreateDirectory(RevisionRoot);
        if(Linked(RevisionRoot)||Linked(path))throw BadChange("Невалидна папка за версии.");
        var list=new List<FileRevision>{new(Path.GetFileName(path),Convert.ToHexString(SHA256.HashData(bytes)),DateTime.Now)};
        if(previous!=null&&WrittenFile(previous)&&Path.GetExtension(previous)==Path.GetExtension(path)&&!Linked(previous)){
            var older=FileVersions(previous);
            if(older[0].Hash==FileDigest(previous))list.AddRange(older.Take(99));
        }
        using var stream=new FileStream(RevisionIndex(path),FileMode.CreateNew);
        JsonSerializer.Serialize(stream,list);
    }
    static async Task<byte[]> RevisionBytes(FileRevision revision,CancellationToken ct){
        var path=Path.Combine(WrittenFolder,revision.Name);
        if(!WrittenFile(path)||Linked(path))throw BadChange("Копието е преместено или изтрито.");
        await using var stream=File.OpenRead(path);
        if(stream.Length>FileLimit)throw BadChange("Файлът е над 25 MB.");
        var data=new byte[stream.Length];await stream.ReadExactlyAsync(data,ct);
        if(Convert.ToHexString(SHA256.HashData(data))!=revision.Hash)throw BadChange("Тази версия е променена извън LocalPilot. Прикачи файла отново.");
        return data;
    }
    async Task RestoreFile(string currentPath,FileRevision target,CancellationToken ct){
        if(active!=null||Observing){Inform("За възстановяване изчакай текущата задача и разреши запис.");return;}
        var data=await RevisionBytes(target,ct);
        if(!AskUser(Notice.Write,"Да възстановя ли тази версия?","Ще създам ново копие и ще го прикача вместо текущите файлове.","Възстанови",target.Name))return;
        ct.ThrowIfCancellationRequested();
        if(active!=null||Observing)return;
        versionSource=currentPath;
        try{
            var plan=new DocPlan("Възстановена версия",[new("content","",target.Name)]);
            await SaveDocumentCopy(Path.GetExtension(currentPath),"Възстанови "+target.Name,plan,null,new(null,null,data),"",ct);
        }finally{versionSource=null;}
    }
    static string Difference(string a,string b){
        var old=a.ReplaceLineEndings("\n").Split('\n');var now=b.ReplaceLineEndings("\n").Split('\n');
        var result=new StringBuilder();
        for(int i=0;i<Math.Max(old.Length,now.Length);i++){
            if(old.ElementAtOrDefault(i)==now.ElementAtOrDefault(i))continue;
            result.AppendLine($"Ред {i+1}");
            if(i<old.Length)result.AppendLine("− "+old[i]);
            if(i<now.Length)result.AppendLine("+ "+now[i]);
            if(result.Length>200000){result.AppendLine("… показана е част от разликите.");break;}
        }
        return result.Length==0?"Текстът съвпада. Оформлението не се сравнява.":result.ToString();
    }
    static byte[] PreviewBytes(string ext,byte[] data,int number){
        using var source=new MemoryStream(data);
        if(ext==".pdf"){
            using var pdf=UglyToad.PdfPig.PdfDocument.Open(data);
            if(number>pdf.NumberOfPages)throw BadChange("Страници • "+pdf.NumberOfPages);
            var page=pdf.GetPage(number);
            using var raster=new ScanPdf(data);
            using var bitmap=raster.Render(number,page.Width,page.Height);
            using var png=new MemoryStream();bitmap.Save(png,System.Drawing.Imaging.ImageFormat.Png);
            return png.ToArray();
        }
        if(ScanImage("a"+ext))return TransformPhoto(data,new("resize","","1600x1600"),".png");
        static string E(string x)=>WebUtility.HtmlEncode(x);
        string body;
        if(ext==".html"){
            body="<iframe sandbox='' style='border:0;width:100%;height:90vh' srcdoc=\""+E(Clip(DecodeText(data),240000))+"\"></iframe>";
        }else if(ext is ".xlsx" or ".tsv" or ".csv"){
            var grid=ReadGrid(ext,data);
            body="<p>"+grid.Count+" реда · преглед до 500 реда и 40 колони</p><table>"+string.Concat(grid.Take(500).Select(row=>"<tr>"+string.Concat(row.Take(40).Select(v=>"<td>"+E(Clip(v,250))+"</td>"))+"</tr>"))+"</table>";
        }else if(ext==".docx"){
            using var zip=new ZipArchive(source,ZipArchiveMode.Read);DocumentReader.ValidateZip(zip);
            using var input=zip.GetEntry("word/document.xml")!.Open();
            using var xml=System.Xml.XmlReader.Create(input,new(){DtdProcessing=System.Xml.DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=24000000});
            var doc=XDocument.Load(xml);
            XNamespace w="http://schemas.openxmlformats.org/wordprocessingml/2006/main";
            string TextOf(XElement x)=>E(string.Concat(x.Descendants(w+"t").Select(n=>n.Value)));
            body=string.Concat(doc.Descendants(w+"body").Single().Elements().Select(p=>p.Name==w+"tbl"?
                "<table>"+string.Concat(p.Elements(w+"tr").Select(r=>"<tr>"+string.Concat(r.Elements(w+"tc").Select(c=>"<td>"+TextOf(c)+"</td>"))+"</tr>"))+"</table>":
                "<p>"+TextOf(p)+"</p>"));
        }else if(Plain(ext))body="<pre>"+E(Clip(DecodeText(data),240000))+"</pre>";
        else body=string.Concat(new DocumentReader().Read(source,ext).Parts.Select(p=>"<article><b>"+E(p.Location)+"</b><p>"+E(p.Text)+"</p></article>"));
        string html="""
        <!doctype html><meta charset="utf-8"><meta http-equiv="Content-Security-Policy" content="default-src 'none'; frame-src about:; style-src 'unsafe-inline'; img-src data:; form-action 'none'; base-uri 'none'">
        <style>body{background:#f4f6fa;color:#17233c;font:16px/1.6 'Segoe UI';margin:20px}main,article{background:white;border-radius:12px;padding:24px;margin-bottom:16px;box-shadow:0 2px 6px #15234012}article{aspect-ratio:16/9}table{border-collapse:collapse;min-width:100%}td{border:1px solid #dfe5ec;padding:7px 12px}tr:first-child{background:#007d78;color:white;font-weight:600}pre{white-space:pre-wrap;overflow-wrap:anywhere;font:15px/1.6 Consolas}p{white-space:pre-wrap;overflow-wrap:anywhere}main>p:first-child{font-size:22px;font-weight:600}</style>
        """+"<main>"+body+"</main>";
        if(Encoding.UTF8.GetByteCount(html)>1800000)throw BadChange("Твърде голям преглед. Отвори файла от чата.");
        return Encoding.UTF8.GetBytes(html);
    }
    void ShowFilePane(string path,bool versions){
        if(driving||building){Inform("Изчакай текущата задача.");return;}
        var list=FileVersions(path);
        if(versions&&list.Count==1){Say("LocalPilot","Това е първата запазена версия. Оригиналът на външен файл остава в неговата папка.",step:true);}
        filePane?.Dispose();CloseTests();Side(true);
        if(browserForm!=null)browserForm.Visible=false;
        var panel=filePane=new Panel{Dock=DockStyle.Fill,BackColor=Color.White,Padding=new Padding(8)};
        split.Panel2.Controls.Add(panel);panel.BringToFront();
        var menu=new FlowLayoutPanel{Dock=DockStyle.Top,AutoSize=true,WrapContents=true};
        var picker=new ComboBox{Dock=DockStyle.Top,DropDownStyle=ComboBoxStyle.DropDownList,Font=F(14)};
        picker.Items.AddRange(list.Cast<object>().ToArray());
        var canvas=new Panel{Dock=DockStyle.Fill};
        var note=new Label{Dock=DockStyle.Bottom,Height=44,Font=F(13),ForeColor=Color.SlateGray};
        panel.Controls.AddRange([canvas,note,picker,menu]);
        var ext=Path.GetExtension(path);
        var stop=new CancellationTokenSource();
        panel.Disposed+=(_,_)=>{if(stop.IsCancellationRequested)return;stop.Cancel();stop.Dispose();if(filePane==panel)filePane=null;};
        int page=1,request=0;
        var restore=Btn("Възстанови");var compare=Btn("Сравни");var close=Btn("Затвори");
        var back=Btn("‹");var forward=Btn("›");
        foreach(var b in new[]{close,compare,restore,back,forward}){b.AutoSize=true;b.Width=46;b.Height=36;menu.Controls.Add(b);}
        back.Visible=forward.Visible=ext==".pdf";
        close.Click+=(_,_)=>{panel.Dispose();Side(false);};
        async Task<string> Lines(byte[] bytes){
            if(Plain(ext))return DecodeText(bytes);
            using var s=new MemoryStream(bytes);
            var result=await RunDocumentWorker(s,ext,false,stop.Token);
            return string.Join("\n",result.Data!.Parts.Where(p=>!p.Statistic).Select(p=>p.Text));
        }
        async Task Draw(bool diff=false){
            int id=++request;
            try{
                if(picker.SelectedItem is not FileRevision rev)return;
                restore.Enabled=picker.SelectedIndex>0&&!Observing;
                compare.Enabled=picker.SelectedIndex>0;
                back.Enabled=page>1;
                note.Text="Зареждам…";
                var data=await RevisionBytes(rev,stop.Token);
                if(id!=request||panel.IsDisposed)return;
                Control content;
                if(diff){
                    string delta=ScanImage(path)?$"Избрана версия • {data.Length:N0} B\nТекуща версия • {new FileInfo(path).Length:N0} B\n"+(list[0].Hash==rev.Hash?"Файловете съвпадат.":"Изображенията се различават."):
                        Difference(await Lines(data),await Lines(await RevisionBytes(list[0],stop.Token)));
                    content=new RichTextBox{ReadOnly=true,Font=new Font("Consolas",11),BackColor=Color.White,Text=delta,DetectUrls=false};
                    note.Text="− Избрана версия     + Текуща версия";
                }else{
                    using var job=new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(new WriteJob(data,new("",[]),PreviewPage:page)));
                    var raw=(await RunDocumentWorker(job,ext,true,stop.Token)).Output!;
                    if(id!=request||panel.IsDisposed)return;
                    if(ext==".pdf"||ScanImage(path)){
                        using var imageStream=new MemoryStream(raw);using var src=Image.FromStream(imageStream);
                        var picture=new PictureBox{SizeMode=PictureBoxSizeMode.Zoom,Image=new Bitmap(src)};
                        picture.Disposed+=(_,_)=>picture.Image?.Dispose();content=picture;
                        note.Text=ext==".pdf"?"Страница "+page:rev.Name;
                    }else{
                        var web=new Microsoft.Web.WebView2.WinForms.WebView2{CreationProperties=new(){UserDataFolder=Path.Combine(root,"FilePreview")}};
                        content=web;web.Dock=DockStyle.Fill;canvas.Controls.Add(web);
                        await web.EnsureCoreWebView2Async();
                        if(panel.IsDisposed||id!=request){web.Dispose();return;}
                        var core=web.CoreWebView2;
                        core.Settings.IsScriptEnabled=false;core.Settings.IsWebMessageEnabled=false;
                        core.Settings.AreDefaultContextMenusEnabled=false;core.Settings.AreDevToolsEnabled=false;
                        bool first=true;
                        core.NavigationStarting+=(_,e)=>{
                            e.Cancel=e.Uri!="about:blank"&&!(first&&e.Uri.StartsWith("data:text/html",StringComparison.OrdinalIgnoreCase));
                            first=false;
                        };
                        core.NavigationCompleted+=(_,e)=>{if(!e.IsSuccess&&!panel.IsDisposed&&id==request)note.Text="Неуспешен преглед • "+e.WebErrorStatus;};
                        core.NewWindowRequested+=(_,e)=>e.Handled=true;
                        core.DownloadStarting+=(_,e)=>e.Cancel=true;
                        core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
                        core.WebResourceRequested+=(_,e)=>{if(!e.Request.Uri.StartsWith("data:")&&!e.Request.Uri.StartsWith("about:"))e.Response=core.Environment.CreateWebResourceResponse(null,403,"Blocked","");};
                        core.NavigateToString(Encoding.UTF8.GetString(raw));
                        note.Text="Преглед на съдържанието • опростено оформление, без скриптове";
                    }
                }
                if(id!=request||panel.IsDisposed){content.Dispose();return;}
                foreach(var c in canvas.Controls.Cast<Control>().Where(c=>c!=content).ToArray())c.Dispose();
                content.Dock=DockStyle.Fill;if(content.Parent==null)canvas.Controls.Add(content);
            }catch(Exception e){if(!panel.IsDisposed&&request==id){note.Text=e.Message;if(page>1)page--;}}
        }
        back.Click+=async(_,_)=>{page=Math.Max(1,page-1);await Draw();};
        forward.Click+=async(_,_)=>{page++;await Draw();};
        compare.Click+=async(_,_)=>await Draw(true);
        restore.Click+=async(_,_)=>{try{if(picker.SelectedItem is FileRevision rev)await RestoreFile(path,rev,stop.Token);}catch(Exception e){if(!panel.IsDisposed)note.Text=e.Message;}};
        picker.SelectedIndexChanged+=async(_,_)=>{page=1;await Draw();};
        picker.SelectedIndex=versions&&list.Count>1?1:0;
        if(versions&&list.Count==1)note.Text="Това е първата версия.";
    }
}
