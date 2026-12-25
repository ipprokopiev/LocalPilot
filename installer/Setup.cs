using System;
using System.IO;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using System.IO.Compression;
using System.Linq;
using System.Web.Script.Serialization;
using System.Security.Cryptography;
using Microsoft.Win32;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

[assembly: AssemblyVersion("__VERSION__.0")]
[assembly: AssemblyTitle("LocalPilot Setup")]
class Setup : Form {
 static string local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), pf=Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
 static string root=local+@"\Programs\LocalPilot", target=root+@"\Current", dotnet=pf+@"\dotnet\dotnet.exe";
 static string[] names={"Microsoft Edge WebView2","Ollama",".NET 10 SDK и Desktop Runtime","Git за история на версиите","Qwen 3.5 · 4B   (~3,3 GB)","Microsoft Visual C++ x64 за OCR"};
 static HttpClient http=new HttpClient{Timeout=TimeSpan.FromMinutes(30)};
 static JavaScriptSerializer json=new JavaScriptSerializer{MaxJsonLength=16000000};
 static string find(string file)=>new[]{local+@"\Programs",pf}.Select(d=>Path.Combine(d,file)).FirstOrDefault(File.Exists);
 static string ollama()=>find(@"Ollama\ollama.exe")??(Environment.GetEnvironmentVariable("PATH")??"").Split(';').Where(x=>Path.IsPathRooted(x.Trim('"'))).Select(x=>Path.Combine(x.Trim('"'),"ollama.exe")).FirstOrDefault(File.Exists);
 static bool edge(){
 const string key=@"Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";
 return new[]{@"HKEY_CURRENT_USER\Software\",@"HKEY_LOCAL_MACHINE\Software\WOW6432Node\"}.Any(k=>Version.TryParse(Registry.GetValue(k+key,"pv","") as string,out var v)&&v.Major>0);
 }
 static string query(string exe,string args){
 if(!File.Exists(exe))return "";
 using(var p=Process.Start(new ProcessStartInfo(exe,args){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true})){
 var t=p.StandardOutput.ReadToEndAsync();
 if(!p.WaitForExit(10000)){p.Kill();return "";}return p.ExitCode==0?t.Result:"";}
 }
 static bool sdk()=>query(dotnet,"--list-sdks").Split('\n').Any(s=>s.StartsWith("10.0.")&&!s.Split(' ')[0].Contains("-"))&&query(dotnet,"--list-runtimes").Contains("Microsoft.WindowsDesktop.App 10.0.");
 static int models(){
 try{using(var h=new HttpClient(new HttpClientHandler{UseProxy=false}){Timeout=TimeSpan.FromSeconds(4)}){
 dynamic tags=json.DeserializeObject(h.GetStringAsync("http://127.0.0.1:11434/api/tags").Result);
 return ((object[])tags["models"]).Length;}}
 catch{return -1;}}
 static bool ocrRuntime(){
 return new[]{"msvcp140.dll","vcruntime140.dll","vcruntime140_1.dll"}.All(name=>{
 var path=Path.Combine(Environment.SystemDirectory,name);
 if(!File.Exists(path))return false;
 var v=FileVersionInfo.GetVersionInfo(path);
 return v.FileMajorPart>14||v.FileMajorPart==14&&v.FileMinorPart>=50;
 });}
 static bool[] scan(){
 int n=models();return new[]{edge(),n>=0||ollama()!=null,sdk(),find(@"Git\cmd\git.exe")!=null,n>0,ocrRuntime()};}
 static void verify(string path,string publisher){
 var info=new ProcessStartInfo(Environment.SystemDirectory+@"\WindowsPowerShell\v1.0\powershell.exe",
 "-NoProfile -NonInteractive -Command \"$s=Get-AuthenticodeSignature -LiteralPath $env:LP_PACKAGE; if($s.Status -ne 'Valid' -or ($s.SignerCertificate.Subject -split ', ') -notcontains ('O='+$env:LP_PUBLISHER)){exit 1};exit 0\""){UseShellExecute=false,CreateNoWindow=true};
 info.EnvironmentVariables["PSModulePath"]=Path.Combine(Path.GetDirectoryName(info.FileName),"Modules");info.RedirectStandardError=true; info.EnvironmentVariables["LP_PACKAGE"]=path;info.EnvironmentVariables["LP_PUBLISHER"]=publisher;
 using(var p=Process.Start(info)){if(!p.WaitForExit(120000)||p.ExitCode!=0)throw new Exception("Неуспешна проверка на цифровия подпис на "+publisher+" "+p.ExitCode+p.StandardError.ReadToEnd());}
 }
 static bool run(string exe,string args,bool elevate=false){
 using(var p=Process.Start(new ProcessStartInfo(exe,args){WorkingDirectory=Path.GetDirectoryName(exe),UseShellExecute=elevate,Verb=elevate?"runas":"",CreateNoWindow=true})){
 p.WaitForExit();if(p.ExitCode==3010||p.ExitCode==1641)return true;
 if(p.ExitCode!=0)throw new Exception(Path.GetFileName(exe)+" приключи с код "+p.ExitCode+".");return false;}}
 static void extract(string dir){
 Directory.CreateDirectory(dir);
 using(var zip=new ZipArchive(Assembly.GetExecutingAssembly().GetManifestResourceStream("payload"),ZipArchiveMode.Read)){
 foreach(var e in zip.Entries){
 if(e.Name=="")continue;
 if(!e.FullName.StartsWith("LocalPilot/"))throw new InvalidDataException();
 string file=Path.GetFullPath(Path.Combine(dir,e.FullName.Substring("LocalPilot/".Length)));
 if(!file.StartsWith(Path.GetFullPath(dir)+@"\",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException();
 Directory.CreateDirectory(Path.GetDirectoryName(file));e.ExtractToFile(file);
 }}
 foreach(var f in new[]{"LocalPilot.exe","coreclr.dll","WebView2Loader.dll"})if(!File.Exists(Path.Combine(dir,f)))throw new InvalidDataException(f);
 }
 // IShellLinkW uses Unicode for both the target and the working directory.
 [ComImport,Guid("000214F9-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
 interface IShellLinkW {
    void GetPath([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder path,int size,IntPtr data,uint flags);
    void GetIDList(out IntPtr list);
    void SetIDList(IntPtr list);
    void GetDescription([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder value,int size);
    void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string value);
    void GetWorkingDirectory([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder value,int size);
    void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string value);
    void GetArguments([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder value,int size);
    void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string value);
    void GetHotkey(out short key);
    void SetHotkey(short key);
    void GetShowCmd(out int cmd);
    void SetShowCmd(int cmd);
    void GetIconLocation([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder file,int size,out int index);
    void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string file,int index);
    void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path,uint reserved);
    void Resolve(IntPtr owner,uint flags);
    void SetPath([MarshalAs(UnmanagedType.LPWStr)] string value);
 }
 static IShellLinkW newLink()=> (IShellLinkW)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("00021401-0000-0000-C000-000000000046")));
 static void link(Environment.SpecialFolder folder){
    links(Environment.GetFolderPath(folder,Environment.SpecialFolderOption.Create),folder==Environment.SpecialFolder.Programs);
 }
 static void links(string directory,bool diagnostics){
    if(string.IsNullOrEmpty(directory))throw new IOException("Windows не върна папка за преките пътища.");
    Directory.CreateDirectory(directory);
    shortcut(Path.Combine(directory,"LocalPilot.lnk"));
    if(diagnostics)shortcut(Path.Combine(directory,"LocalPilot Диагностика.lnk"),"--diagnostics");
 }
 static void shortcut(string path,string arguments=""){
    string exe=Path.Combine(target,"LocalPilot.exe");
    var link=newLink();
    try{
        link.SetPath(exe);link.SetWorkingDirectory(target);link.SetArguments(arguments);
        ((IPersistFile)link).Save(path,true);
    }finally{Marshal.FinalReleaseComObject(link);}
    var check=newLink();
    try{
        ((IPersistFile)check).Load(path,0);
        var file=new StringBuilder(32768);var args=new StringBuilder(1024);
        check.GetPath(file,file.Capacity,IntPtr.Zero,4);check.GetArguments(args,args.Capacity);
        if(!string.Equals(file.ToString(),exe,StringComparison.OrdinalIgnoreCase)||args.ToString()!=arguments)
            throw new IOException("Невалиден пряк път: "+path);
    }finally{Marshal.FinalReleaseComObject(check);}
 }
 static void installLinks(bool desktop){
    foreach(var folder in desktop?new[]{Environment.SpecialFolder.Programs,Environment.SpecialFolder.DesktopDirectory}:new[]{Environment.SpecialFolder.Programs}){
        try{link(folder);}
        catch(Exception ex){MessageBox.Show("LocalPilot е инсталиран. Не успях да създам всички преки пътища.\n\nМожеш да го отвориш от:\n"+Path.Combine(target,"LocalPilot.exe")+"\n\n"+ex.GetBaseException().Message,"LocalPilot",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
    }
 }
 static void verifyLaunch(string folder,string version){
 var start=new ProcessStartInfo(Path.Combine(folder,"LocalPilot.exe"),"--verify-install "+version){
 WorkingDirectory=folder,UseShellExecute=false,CreateNoWindow=true};
 using(var test=Process.Start(start)){
 if(!test.WaitForExit(45000)){test.Kill();test.WaitForExit();throw new TimeoutException("Проверката на новата версия отне твърде дълго.");}
 if(test.ExitCode!=0)throw new InvalidDataException("Новата версия не премина проверката за стартиране. Провери WebView2. Файловете на текущата инсталация са запазени.");
 }}
 // The app starts the updater from FormClosed and can exit between any two
 // process queries. Only ignore a failed lookup after confirming the exit.
 static bool waitForParent(Process parent){
    if(parent.WaitForExit(0))return true;
    try{
        if(!string.Equals(parent.ProcessName,"LocalPilot",StringComparison.OrdinalIgnoreCase))return false;
    }catch(InvalidOperationException){if(parent.WaitForExit(0))return true;throw;}
    catch(System.ComponentModel.Win32Exception){if(parent.WaitForExit(0))return true;throw;}
    return parent.WaitForExit(90000);
 }
 static bool runningFrom(string directory){
    bool busy=false;
    foreach(var process in Process.GetProcessesByName("LocalPilot")){
        using(process){
            try{
                if(process.WaitForExit(0))continue;
                string path=process.MainModule?.FileName;
                if(string.IsNullOrEmpty(path)||string.Equals(Path.GetDirectoryName(path),Path.GetFullPath(directory),StringComparison.OrdinalIgnoreCase))busy=true;
            }catch(InvalidOperationException){if(!process.WaitForExit(0))busy=true;}
            catch(System.ComponentModel.Win32Exception){busy=true;}
        }
    }
    return busy;
 }
 static void deploy(){
 Directory.CreateDirectory(root);
 string stage=root+@"\"+Guid.NewGuid().ToString("N");
 try{
 extract(stage);
 verifyLaunch(stage,"__VERSION__");
 string backup=stage+".old";
 if(Directory.Exists(target)){
 if(!File.Exists(target+@"\.lp-installed"))throw new Exception("Папката вече съдържа други файлове. Провери "+target);
 if(runningFrom(target))throw new Exception("Затвори LocalPilot и опитай отново.");
 Directory.Move(target,backup);}
 try{File.WriteAllText(stage+@"\.lp-installed","__VERSION__");Directory.Move(stage,target);}
 catch{if(Directory.Exists(backup))Directory.Move(backup,target);throw;}
 if(Directory.Exists(backup)){
 foreach(string file in Directory.GetFiles(target,"*",SearchOption.AllDirectories)){
 string old=backup+file.Substring(target.Length);
 if(File.Exists(old))File.Delete(old);}
 foreach(string folder in Directory.GetDirectories(target,"*",SearchOption.AllDirectories).OrderByDescending(x=>x.Length)){
 string old=backup+folder.Substring(target.Length);
 if(Directory.Exists(old)&&!Directory.EnumerateFileSystemEntries(old).Any())Directory.Delete(old);}
 if(!Directory.EnumerateFileSystemEntries(backup).Any())Directory.Delete(backup);
 }
 }finally{if(Directory.Exists(stage))Directory.Delete(stage,true);}
 }
 Label status; ProgressBar bar;Button start;CheckBox[] checks=new CheckBox[names.Length];Label[] states=new Label[names.Length];CheckBox desktop;
 bool busy,done,reboot;
 volatile bool downloading,stop;
 void checkStop(){if(stop)throw new OperationCanceledException("Изтеглянето е спряно.");}
 T add<T>(T c,int x,int y,int w,int h)where T:Control{c.SetBounds(x,y,w,h);Controls.Add(c);return c;}
 Setup(){
 Font=new Font("Segoe UI",10);AutoScaleMode=AutoScaleMode.Dpi;AutoScaleDimensions=new SizeF(96,96);
 Text="Инсталиране на LocalPilot";Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);BackColor=Color.White;ForeColor=Color.FromArgb(29,38,62);FormBorderStyle=FormBorderStyle.FixedSingle;MaximizeBox=false;StartPosition=FormStartPosition.CenterScreen;ClientSize=new Size(572,498);
 add(new PictureBox{Image=Icon.ToBitmap(),SizeMode=PictureBoxSizeMode.CenterImage},22,22,44,44);
 add(new Label{Text="LocalPilot",Font=new Font("Segoe UI Semibold",21)},76,20,242,48);
 add(new Label{Text="__VERSION__    ·    Windows x64",ForeColor=Color.SlateGray,TextAlign=ContentAlignment.MiddleRight},320,23,220,40);
 add(new Label{Text="Ще се изтеглят само липсващите избрани компоненти."},30,83,520,30);
 for(int i=0;i<names.Length;i++){
 checks[i]=add(new CheckBox{Enabled=false,Text=names[i],Checked=i!=3},32,113+i*31,318,30);
 states[i]=add(new Label{Text="Проверка…",TextAlign=ContentAlignment.MiddleRight},354,113+i*31,184,30);}
 desktop=add(new CheckBox{Text="Пряк път на работния плот",Checked=true},32,306,400,30);
 status=add(new Label{ForeColor=Color.SlateGray,Text="Проверявам компютъра…"},30,350,514,55);
 bar=add(new ProgressBar{Style=ProgressBarStyle.Marquee},32,409,505,6);
 start=add(new Button{Text="Инсталирай",Enabled=false,FlatStyle=FlatStyle.Flat,ForeColor=Color.White,BackColor=Color.FromArgb(72,81,218)},348,436,191,42);
 start.FlatAppearance.BorderSize=0;
 add(new Button{Text="Затвори",FlatStyle=FlatStyle.Flat},30,436,116,42).Click+=(s,e)=>Close();
 FormClosing+=(s,e)=>{e.Cancel=busy;if(busy&&downloading){stop=true;status.Text="Спирам изтеглянето…";}};
 Shown+=async(s,e)=>await execute(false);
 start.Click+=async(s,e)=>{if(done){try{Process.Start(new ProcessStartInfo(target+@"\LocalPilot.exe"){WorkingDirectory=target});Close();}catch(Exception ex){MessageBox.Show(ex.Message);}return;}await execute(true);};
 }
 void report(string msg,int percent=-1){Invoke(new Action(()=>{status.Text=msg;bar.Style=percent<0?ProgressBarStyle.Marquee:ProgressBarStyle.Continuous;if(percent>=0)bar.Value=Math.Min(100,percent);}));}

 static dynamic sdkFile(){
 dynamic data=json.DeserializeObject(http.GetStringAsync("https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json").GetAwaiter().GetResult());
 foreach(dynamic release in data["releases"])foreach(dynamic kit in release["sdks"])
 if(kit["version"]==data["latest-sdk"])foreach(dynamic f in kit["files"])
 if(f["rid"]=="win-x64"&&((string)f["url"]).StartsWith("https://builds.dotnet.microsoft.com/dotnet/Sdk/10.0.")&&((string)f["url"]).EndsWith(".exe"))return f;
 throw new Exception("Липсва версия на .NET 10 за Windows x64.");}
 void install(int i,string tmp){
 string title=names[i];report("Подготвям "+title+"…");
 if(i==3){
 var winget=local+@"\Microsoft\WindowsApps\winget.exe";
 if(!File.Exists(winget))throw new Exception("За Git инсталирай App Installer от Microsoft Store или махни отметката за Git.");
 reboot|=run(winget,"install --id Git.Git --exact --source winget --silent --accept-source-agreements --accept-package-agreements --disable-interactivity");return;}
 if(i==4){
 int n=models();string cli=ollama();
 if(n<0&&cli!=null){
 Process.Start(new ProcessStartInfo(cli,"serve"){UseShellExecute=false,CreateNoWindow=true});
 for(int j=0;j<20&&n<0;j++){System.Threading.Thread.Sleep(1000);n=models();}}
 if(n<0)throw new Exception("Стартирай Ollama и опитай отново.");
 if(n>0)return;
 report("Изтеглям Qwen 3.5 · 4B чрез Ollama…");
 using(var h=new HttpClient(new HttpClientHandler{UseProxy=false}){Timeout=TimeSpan.FromHours(4)})
 using(var req=new HttpRequestMessage(HttpMethod.Post,"http://127.0.0.1:11434/api/pull"){Content=new StringContent("{\"model\":\"qwen3.5:4b\"}",System.Text.Encoding.UTF8,"application/json")})
 using(var response=h.SendAsync(req,HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult())
 using(var reader=new StreamReader(response.EnsureSuccessStatusCode().Content.ReadAsStreamAsync().Result)){
 string line;downloading=true;while((line=reader.ReadLine())!=null){checkStop();
 dynamic row=json.DeserializeObject(line);if(row.ContainsKey("error"))throw new Exception((string)row["error"]);
 if(row.ContainsKey("completed")&&row.ContainsKey("total")&&row["total"]>0){
 long bytes=row["completed"];report("Qwen 3.5 · 4B   "+bytes/1048576+" MB от "+row["total"]/1048576+" MB",(int)(bytes*100/row["total"]));}
 if(row["status"]=="success"){downloading=false;return;}}}
 throw new Exception("Изтеглянето на модела беше прекъснато.");}
 string url=i==0?"https://go.microsoft.com/fwlink/p/?LinkId=2124703":"https://ollama.com/download/OllamaSetup.exe",hash=null;
 if(i==2){dynamic f=sdkFile();url=f["url"];hash=f["hash"];}
 if(i==5)url="https://aka.ms/vc14/vc_redist.x64.exe";
 string file=Path.Combine(tmp,i==5?"vc_redist.x64.exe":new[]{"MicrosoftEdgeWebView2Setup.exe","OllamaSetup.exe","dotnet-sdk.exe"}[i]);
 using(var resp=http.GetAsync(url,HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult())
 using(var src=resp.EnsureSuccessStatusCode().Content.ReadAsStreamAsync().Result)
 using(var dest=File.Create(file)){
 long size=resp.Content.Headers.ContentLength??0;byte[] buf=new byte[131072];int read;var clock=Stopwatch.StartNew();
 downloading=true;while((read=src.Read(buf,0,buf.Length))>0){checkStop();dest.Write(buf,0,read);if(clock.ElapsedMilliseconds>250){report("Изтеглям "+title+" · "+dest.Length/1048576+" MB",size>0?(int)(100*dest.Length/size):-1);clock.Restart();}}}
 downloading=false;checkStop();report("Проверявам "+title+"…");
 if(hash!=null)using(var sha=SHA512.Create())using(var stream=File.OpenRead(file))
 if(!string.Equals(BitConverter.ToString(sha.ComputeHash(stream)).Replace("-",""),hash,StringComparison.OrdinalIgnoreCase))throw new Exception("Грешна контролна сума на .NET SDK.");
 verify(file,i==1?"Ollama Inc.":"Microsoft Corporation");
 report("Инсталирам "+title+"…");
 reboot|=run(file,i==5?"/install /quiet /norestart":new[]{"/silent /install","/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-","/install /quiet /norestart"}[i],i==2||i==5);
 }
 async Task execute(bool installNow){
 stop=false;busy=true;start.Enabled=desktop.Enabled=false;foreach(var c in checks)c.Enabled=false;
 string tmp=Path.Combine(Path.GetTempPath(),"LP-"+Guid.NewGuid().ToString("N"));
 try{
 if(installNow)Directory.CreateDirectory(tmp);
 var have=await Task.Run(()=>scan());
 for(int i=0;i<names.Length;i++){
 if(installNow&&!have[i]&&checks[i].Checked){
 states[i].Text="Инсталиране…";
 await Task.Run(()=>install(i,tmp));
 have=await Task.Run(()=>scan());
 if(!have[i]&&(!reboot||i==3||i==4))throw new Exception("Не открих "+names[i]+" след инсталацията. Опитай отново.");}
 states[i].Text=have[i]?(i==4?"Има модел":"Налично"):"Липсва";
 states[i].ForeColor=have[i]?Color.Teal:Color.DarkSlateBlue;
 if(!installNow){checks[i].Checked=!have[i]&&i!=3;checks[i].Enabled=i>=2&&!have[i];}
 }
 if(installNow){
 report("Инсталирам LocalPilot __VERSION__…");
 await Task.Run(()=>deploy());installLinks(desktop.Checked);
 done=true;start.Text="Отвори LocalPilot";report(reboot?"Инсталацията завърши. Рестартирай Windows преди първото стартиране.":"Готово! LocalPilot е инсталиран.",100);
 }else report("Инсталация за текущия потребител. За .NET, Git и Visual C++ Windows може да поиска администраторски права.",0);
 }catch(Exception ex){
 string err=ex.GetBaseException().Message;
 status.Text="Инсталацията не завърши. "+err;
 MessageBox.Show(this,err,"LocalPilot",MessageBoxButtons.OK,MessageBoxIcon.Warning);
 start.Text="Опитай отново";for(int i=2;i<names.Length;i++)checks[i].Enabled=true;bar.Style=ProgressBarStyle.Continuous;}
 finally{downloading=false;busy=false;start.Enabled=!done||!reboot;desktop.Enabled=!done;try{if(Directory.Exists(tmp))Directory.Delete(tmp,true);}catch{}}
 }
 [STAThread]static int Main(string[] args){
 ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
 Application.EnableVisualStyles(); if(args.Length==2&&args[0]=="--update"){
 try{
 int pid;
 if(!int.TryParse(args[1],out pid)||pid<=0)return 4;
 Process parent;
 try{parent=Process.GetProcessById(pid);}
 catch(ArgumentException){parent=null;}
 if(parent!=null)using(parent){
 if(!waitForParent(parent))return 4;}
 string marker=Path.Combine(target,".lp-installed");
 if(File.Exists(marker)&&Version.Parse(File.ReadAllText(marker))>=Version.Parse("__VERSION__"))return 0;
 deploy();
 installLinks(false);
 return 0;
 }catch(Exception e){MessageBox.Show("Не успях да обновя LocalPilot. "+e.Message,"Обновяване");return 1;}
 }
 if(args.Length==2&&args[0]=="--verify"){
 try{string dir=Path.GetFullPath(args[1]);if(Directory.Exists(dir))return 2;
 root=dir+".stage";target=dir;deploy();links(dir+".links",true);
 using(var form=new Setup())using(var bmp=new Bitmap(form.Width,form.Height)){form.Opacity=0;form.ShowInTaskbar=false;form.Show();Application.DoEvents();while(form.busy){Application.DoEvents();System.Threading.Thread.Sleep(20);}if(!form.start.Enabled)return 7;form.DrawToBitmap(bmp,new Rectangle(Point.Empty,form.Size));form.Close();bmp.Save(dir+".png");}
 File.WriteAllText(dir+".txt",string.Join(",",scan())+" "+sdkFile()["url"]);if(ollama()!=null)verify(ollama(),"Ollama Inc.");verify(dotnet,"Microsoft Corporation");try{verify(dotnet,"Ollama Inc.");return 3;}catch(Exception ex){if(!ex.Message.EndsWith(" 1"))throw;}return 0;}
 catch(Exception e){Console.Error.WriteLine(e);return 1;}}
 Application.Run(new Setup());return 0;}
}
