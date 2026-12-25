using System.Text.RegularExpressions;

partial class Pilot {
    static bool IsScanRequest(string text)=>Regex.IsMatch(text.Trim(),@"(?i)^(?:/?ocr\b|(?:извлечи|разпознай|препиши|разчети|прочети|сканирай)\s+(?:ми\s+)?(?:целия\s+)?(?:текст(?:а)?|скан\w*|снимката|фактурата|документа)\b|(?:прехвърли|превърни|конвертирай)\s+(?:скан\w*|снимката|pdf\w*)\s+в\s+(?:word|уърд|docx)\b)");
    readonly Button scanButton=Btn("OCR");
    void ScanCommands(ContextMenuStrip menu){
        foreach(var (label,cmd) in new[]{("OCR · Извлечи текста","/ocr"),("OCR · Прехвърли в Word","/ocr word")}){
            menu.Items.Add(label,null,async(_,_)=>{
                if(active!=null)return;
                string draft=input.Text;
                input.Text=cmd;
                await Run();
                if(!IsDisposed&&draft!=""&&(input.Text==cmd||input.TextLength==0))input.Text=draft;
            });
        }
    }
    bool PrepareScan(){
        string text=input.Text.Trim();
        if(photo==null&&documents.Count==0&&Regex.IsMatch(text,@"(?i)^/ocr\b")){
            using var picker=new OpenFileDialog{Multiselect=true,Title="Избери сканирани документи",Filter="Сканирани документи|*.pdf;"+ScanPatterns};
            if(picker.ShowDialog(this)!=DialogResult.OK)return true;
            try{AttachFiles(picker.FileNames);}catch(Exception e){Inform(e.Message,true);return true;}
        }
        if(photo!=null&&text.Length==0){input.Text="/ocr";text="/ocr";}
        if(photo!=null&&(ToolIntent(text) is {TaskText:not "files"}||IsScanRequest(text)||text.StartsWith("/find ",StringComparison.OrdinalIgnoreCase)||text.StartsWith("/word ",StringComparison.OrdinalIgnoreCase))){
            byte[] data=Convert.FromBase64String(photo);
            ClearAttachment();documents.Add(new(photoName){Pixels=data});RefreshDocuments();
        }
        return false;
    }
    async Task<DocData> ReadAttachment(AttachedDoc file,CancellationToken ct){
        status.Text="Чета · "+file.Name;
        var progress=new Progress<string>(page=>{
            if(!IsDisposed&&active!=null&&!ct.IsCancellationRequested)status.Text="OCR · страница "+page+" · "+file.Name;
        });
        if(file.Pixels==null)return await ExtractDocument(file.FileName,ct,progress);
        using var buffer=new MemoryStream(file.Pixels,false);
        return (await RunDocumentWorker(buffer,".png",false,ct,progress)).Data!;
    }
    async Task OutputScan(string question,CancellationToken ct){
        var pages=new List<(string Source,string Text)>();
        var notes=new List<string>();
        foreach(var file in documents.ToList()){
            var data=file.Data??=await ReadAttachment(file,ct);
            notes.AddRange(data.Notes.Select(n=>file.Name+" · "+n));
            foreach(var group in data.Parts.Where(p=>!p.Statistic).GroupBy(p=>p.Location))
                pages.Add((file.Name+" · "+group.Key,string.Concat(group.Select(p=>p.Text)).Trim()));
        }
        ct.ThrowIfCancellationRequested();
        string warnings=string.Join("\n",notes);
        if(Regex.IsMatch(question,@"(?i)\b(?:word|docx|уърд)\b")){
            if(warnings!="")Say("LocalPilot",warnings);
            var changes=new List<DocChange>();
            foreach(var page in pages){
                if(pages.Count>1)changes.Add(new("heading","",page.Source));
                changes.Add(new("paragraph","",page.Text));
            }
            var plan=new DocPlan("Извлечен текст",changes);
            await WriteFromChat(new(".docx",question,false,plan),question,"OCR",ct);
            return;
        }
        var result=new System.Text.StringBuilder();
        if(warnings!="")result.AppendLine(warnings).AppendLine();
        string fence=new((char)96,3);
        foreach(var page in pages){
            if(result.Length+page.Text.Length>60000){
                result.AppendLine("Останалият текст не е показан. Използвай /ocr word за по-дълги документи или /find за търсене.");break;
            }
            result.AppendLine(page.Source).AppendLine(fence+"text").AppendLine(page.Text.Replace(fence,"‘‘‘")).AppendLine(fence).AppendLine();
        }
        SaveReply(question,result.ToString().Trim());
    }
}
