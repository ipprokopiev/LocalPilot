using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

partial class Pilot
{
    static readonly Version InstalledVersion = typeof(Pilot).Assembly.GetName().Version!;
    static readonly string ReleaseBase = "https://github.com/ipprokopiev/LocalPilot/releases/";
    static string UpdateCache => Path.Combine(root, "Updates");
    static readonly HttpClient ReleaseClient = new() { Timeout = TimeSpan.FromMinutes(15) };
    readonly System.Windows.Forms.Timer releaseTimer = new() { Interval = 6 * 3600000 };
    readonly ToolStripMenuItem updateButton = new("Обновяване");
    readonly ToolStripMenuItem autoUpdates = new("Автоматични проверки") { CheckOnClick=true };
    static string ManualOnly => Path.Combine(UpdateCache,"manual-only");
    Task<string>? releaseCheck;
    (string path, string hash, Version version)? pendingRelease;

    static (Version version,string hash) ReadRelease(string manifest)
    {
        var items = manifest.Trim().Split('|');
        if(items.Length != 3) throw new InvalidDataException("Невалиден пакет.");
        using var key = RSA.Create();
        using var reader = new StreamReader(typeof(Pilot).Assembly.GetManifestResourceStream("update.pub")!);
        key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(reader.ReadToEnd()),out _);
        if(!key.VerifyData(Encoding.ASCII.GetBytes(items[0]+"|"+items[1]),Convert.FromBase64String(items[2]),
            HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1))
            throw new InvalidDataException("Невалиден подпис на версията.");
        var version = Version.Parse(items[0]);
        if(version.ToString(3)!=items[0] || items[1].Length!=64 || !items[1].All(Uri.IsHexDigit))
            throw new InvalidDataException("Невалидна версия.");
        return (version,items[1]);
    }

    static bool CorrectHash(Stream stream,string hash) =>
        Convert.ToHexString(SHA256.HashData(stream)).Equals(hash,StringComparison.OrdinalIgnoreCase);

    void EnableUpdates()
    {
        autoUpdates.Checked=!File.Exists(ManualOnly);
        autoUpdates.Click+=(_,_)=>{
            try{
                Directory.CreateDirectory(UpdateCache);
                if(autoUpdates.Checked) File.Delete(ManualOnly);
                else File.WriteAllText(ManualOnly,"1");
                releaseTimer.Enabled=autoUpdates.Checked;
            }catch(Exception e){
                autoUpdates.Checked=!autoUpdates.Checked;
                MessageBox.Show(this,e.Message,"Настройката не беше запазена");
            }
        };
        updateButton.Click += async (_,_) => await CheckRelease(true);
        releaseTimer.Tick += async (_,_) => await CheckRelease(false);
        Shown += async (_,_) => {
            releaseTimer.Enabled=autoUpdates.Checked;
            await Task.Delay(5000);
            if(!IsDisposed) await CheckRelease(false);
        };
        FormClosed += (_,_) => {
            releaseTimer.Dispose();
            if(pendingRelease is not {} next) return;
            try {
                using var exe = File.OpenRead(next.path);
                if(!CorrectHash(exe,next.hash))throw new InvalidDataException("Пакетът е променен.");
                Process.Start(new ProcessStartInfo(next.path,"--update "+Environment.ProcessId)
                    { UseShellExecute=false, WorkingDirectory=UpdateCache });
            } catch(Exception e) { MessageBox.Show(e.Message,"Обновяването е спряно"); }
        };
    }

    static bool IsUpdateCommand(string text){
        var command=System.Text.RegularExpressions.Regex.Replace(text.Trim().TrimEnd('.','!').ToLowerInvariant(),@"\s+"," ");
        return System.Text.RegularExpressions.Regex.IsMatch(command,
            @"^(?:(?:/pc\b|pc/|/рс\b|рс/)\s*)?(?:/update|(?:моля,? )?(?:обнови|актуализирай|ъпдейтни|update) local ?pilot(?: (?:до (?:най-)?(?:последна(?:та)?|нова(?:та)?) версия|to (?:the )?latest(?: version)?))?|/update local ?pilot)$");
    }

    async Task UpdateFromChat(){
        if(photo!=null){Inform("Премахни снимката преди обновяване.");return;}
        var command=input.Text.Trim();
        input.Clear();
        if(monitorPane.Visible)ToggleView(false);
        Say("ТИ",command);
        var chatKey=ChatKey;
        if(pendingRelease==null)Say("LocalPilot","Проверявам за обновяване в GitHub…");
        var result=await FetchRelease();
        if(IsDisposed||ChatKey!=chatKey)return;
        Say("LocalPilot",result);
        history.Add(new("user",command));
        history.Add(new("assistant",result));
        try{Persist();}catch(Exception e){Diagnostics.Error("updates.chat",e);status.Text="Не успях да запазя разговора.";}
        if(pendingRelease is {} next && active==null && input.TextLength==0 && photo==null &&
            AskUser(Notice.Update,"Да инсталирам ли LocalPilot "+next.version+" сега?",
                "Приложението ще се затвори. Ако отложиш, обновяването ще се инсталира при следващото затваряне.",
                "Инсталирай сега") && active==null)Close();
    }

    Task<string> FetchRelease(){
        if(pendingRelease is {} next)return Task.FromResult("Версия "+next.version+" е изтеглена и проверена. Ще се инсталира при затваряне.");
        if(releaseCheck is {IsCompleted:false})return releaseCheck;
        return releaseCheck=DownloadRelease();
    }

    async Task CheckRelease(bool manual)
    {
        if(!manual && !autoUpdates.Checked)return;
        if(pendingRelease!=null){
            if(manual && active==null){ if(MessageBox.Show(this,"Да затворя LocalPilot и да инсталирам новата версия?","Обновяване",MessageBoxButtons.YesNo)==DialogResult.Yes && active==null) Close(); }
            else if(manual)MessageBox.Show(this,"Версията ще се инсталира след затваряне на LocalPilot.");
            return;
        }
        var result=await FetchRelease();
        if(manual&&!IsDisposed)MessageBox.Show(this,result,"Обновяване");
    }

    async Task<string> DownloadRelease(){
        updateButton.Enabled=false;
        updateButton.ToolTipText="";
        autoUpdates.Enabled=false;
        string title=Text;
        string? temp=null;
        try {
            updateButton.Text="Проверявам…";
            using var request=new HttpRequestMessage(HttpMethod.Get,ReleaseBase+"latest/download/LocalPilot.update?check="+DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            using var info=await ReleaseClient.SendAsync(request,HttpCompletionOption.ResponseHeadersRead);
            info.EnsureSuccessStatusCode();
            await info.Content.LoadIntoBufferAsync(4096);
            var (version,hash)=ReadRelease(await info.Content.ReadAsStringAsync());
            if(version<=InstalledVersion){
                return version.ToString(3)==InstalledVersion.ToString(3)?"Използваш последната версия "+InstalledVersion.ToString(3)+".":
                    "Инсталирана версия "+InstalledVersion.ToString(3)+". В GitHub няма по-нова версия.";
            }
            Directory.CreateDirectory(UpdateCache);
            string file=Path.Combine(UpdateCache,"LocalPilot-"+version+".exe");
            updateButton.Text="Свалям "+version;
            if(!File.Exists(file) || !await Task.Run(()=>{using var f=File.OpenRead(file);return CorrectHash(f,hash);})){
                temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
                using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(20));
                using var resp=await ReleaseClient.GetAsync(ReleaseBase+"download/v"+version+"/LocalPilotSetup.exe",HttpCompletionOption.ResponseHeadersRead,timeout.Token);
                resp.EnsureSuccessStatusCode();
                long total=resp.Content.Headers.ContentLength??0;
                long last=-1;
                await using(var dst=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,81920,true)){
                    using var src=await resp.Content.ReadAsStreamAsync(timeout.Token);
                    var buffer=new byte[131072];
                    int count;
                    while((count=await src.ReadAsync(buffer,timeout.Token))>0){
                        if(dst.Length+count>512L*1024*1024)throw new InvalidDataException("Прекалено голям пакет.");
                        await dst.WriteAsync(buffer.AsMemory(0,count),timeout.Token);
                        long progress=total>0 ? dst.Length*100/total : dst.Length/1048576;
                        if(progress!=last){
                            last=progress;
                            updateButton.Text=$"Свалям {version} · {progress}"+(total>0?"%":" MB");
                            Text=title+" · "+updateButton.Text;
                        }
                    }
                }
                using(var f=File.OpenRead(temp))
                    if(!CorrectHash(f,hash))throw new InvalidDataException("Повреден пакет.");
                File.Move(temp,file,true);
            }
            pendingRelease=(file,hash,version);
            Text=title+" · "+version+" ще се инсталира при затваряне";
            return "Изтеглих и проверих LocalPilot "+version+". Ще се инсталира при затваряне.";
        }catch(Exception e){
            Diagnostics.Error("updates.error",e);
            updateButton.ToolTipText=e.Message;
            return "Не успях да завърша обновяването. "+e.Message;
        }finally{
            try{if(temp!=null)File.Delete(temp);}catch(IOException){}
            if(!IsDisposed){
                if(pendingRelease==null)Text=title;
                autoUpdates.Enabled=true;
                updateButton.Enabled=true;
                updateButton.Text=pendingRelease==null?"Обновяване":"Инсталирай "+pendingRelease.Value.version;
            }
        }
    }
}


