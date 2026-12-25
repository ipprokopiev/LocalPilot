using System.Drawing.Imaging;

partial class Pilot {
    readonly PictureBox thumbnail=new(){Dock=DockStyle.Left,Width=76,Padding=new Padding(0,0,10,5),Visible=false,
        SizeMode=PictureBoxSizeMode.Zoom,BackColor=Color.White,AccessibleName="Прикачена снимка"};

    void ClearAttachment(){
        ClearDocuments();
        photo=null;
        var old=thumbnail.Image;thumbnail.Image=null;old?.Dispose();
        thumbnail.Visible=false;removePhoto.Visible=false;
    }

    string photoName="Снимка.png";
    void AttachPicture(byte[] bytes,string label){
        if(bytes.Length>8000000)throw new IOException("Снимката е над 8 MB. Избери по-малка снимка.");
        using var buffer=new MemoryStream(bytes);
        using var image=Image.FromStream(buffer);
        var ratio=Math.Min(1,150d/Math.Max(image.Width,image.Height));
        var small=new Bitmap(image,Math.Max(1,(int)(image.Width*ratio)),Math.Max(1,(int)(image.Height*ratio)));
        ClearAttachment();
        photoName=ScanImage(label)?Path.GetFileName(label):"Снимка.png";
        photo=Convert.ToBase64String(bytes);
        thumbnail.Image=small;thumbnail.Visible=true;removePhoto.Visible=true;
        removePhoto.Enabled=true;pilotWeb.Visible=false;
        thumbnail.Cursor=Cursors.Hand;
        tips.SetToolTip(thumbnail,label+" • "+image.Width+" × "+image.Height+" • Натисни за OCR");
        status.Text="Прикачена снимка • Натисни миниатюрата или напиши /ocr за извличане на текст.";
        input.Focus();
    }

    void PastePicture(KeyEventArgs e,Func<IDataObject?> read){
        if(e.KeyData!=(Keys.Control|Keys.V))return;
        try{
            var data=read();
            if(data==null)return;
            if(data.GetDataPresent(DataFormats.FileDrop)&&data.GetData(DataFormats.FileDrop) is string[] docs&&docs.Any(FileInput)){
                e.SuppressKeyPress=true;AttachFiles(docs);return;
            }
            if(data.GetDataPresent(DataFormats.FileDrop)&&data.GetData(DataFormats.FileDrop) is string[] files&&
               files.Length>0&&Path.GetExtension(files[0]).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg"){
                e.SuppressKeyPress=true;
                if(files.Length!=1)throw new IOException("Копирай една снимка за съобщението.");
                var file=new FileInfo(files[0]);
                if(file.Length>8000000)throw new IOException("Снимката е над 8 MB.");
                AttachPicture(File.ReadAllBytes(file.FullName),file.Name);return;
            }
            if(data.GetDataPresent("PNG",false)&&data.GetData("PNG",false) is MemoryStream png){
                e.SuppressKeyPress=true;
                AttachPicture(png.ToArray(),"От клипборда");return;
            }
            if(!data.GetDataPresent(DataFormats.Bitmap))return;
            e.SuppressKeyPress=true;
            if(data.GetData(DataFormats.Bitmap) is not Image bitmap)throw new IOException("Не успях да прочета снимката.");
            using var buffer=new MemoryStream();
            bitmap.Save(buffer,ImageFormat.Png);
            AttachPicture(buffer.ToArray(),"От клипборда");
        }catch(Exception error){status.Text="Неуспешно поставяне • "+error.Message;}
    }
}
