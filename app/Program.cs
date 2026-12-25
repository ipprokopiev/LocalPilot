using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
partial class Pilot:Form{
 static HttpClient api=new(){BaseAddress=new("http://127.0.0.1:11434/"),Timeout=TimeSpan.FromMinutes(10)};
 static Color bg=Color.FromArgb(22,25,34),panel=Color.FromArgb(36,41,54),mint=Color.FromArgb(121,230,193);
 RichTextBox log=new(){Dock=DockStyle.Fill,ReadOnly=true,BackColor=bg,BorderStyle=BorderStyle.None,ForeColor=Color.WhiteSmoke,DetectUrls=false};
 TextBox input=new(){Dock=DockStyle.Fill,Multiline=true,PlaceholderText="Напиши съобщение…    Enter за изпращане",BackColor=panel,ForeColor=Color.White,BorderStyle=BorderStyle.None,ScrollBars=ScrollBars.Vertical};
 ComboBox model=new(){Width=215,DropDownStyle=ComboBoxStyle.DropDownList};
 CheckBox agent=new(){Text="Управление",AutoSize=true};
 Label status=new(){Dock=DockStyle.Bottom,Height=35,ForeColor=Color.Silver,AutoEllipsis=true};
 Button send=Btn("Изпрати ↑"),folder=Btn("Проект"),reset=Btn("Нов чат"),reload=Btn("↻");

 static Color ink=Color.FromArgb(25,33,49),blue=Color.FromArgb(34,99,226),soft=Color.FromArgb(240,244,250),muted=Color.FromArgb(89,101,123);
 static Font F(float size,bool bold=false)=>new(bold?"Segoe UI Semibold":"Segoe UI",size,FontStyle.Regular,GraphicsUnit.Pixel);
 class Key:Button{
 public Key(){FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;Cursor=Cursors.Hand;Height=40;Width=180;BackColor=soft;ForeColor=ink;Font=F(15,true);}
 protected override void OnPaint(PaintEventArgs e){
 var g=e.Graphics;g.Clear(Parent is Surface surface?surface.Tint:Parent?.BackColor??Color.White);g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
 bool hover=ClientRectangle.Contains(PointToClient(MousePosition))&&Enabled;
 var color=!Enabled?soft:hover?(MouseButtons==MouseButtons.Left?ControlPaint.Dark(BackColor,.12f):BackColor==blue?Color.RoyalBlue:BackColor==Color.Firebrick?Color.FromArgb(155,30,30):Color.FromArgb(221,231,247)):BackColor;
 using var b=new SolidBrush(color);
 g.FillRoundedRectangle(b,new Rectangle(1,1,Width-2,Height-2),new Size(19,19));
 var glyph=Text switch{"Windows и приложения"=>"\uE7F4","Проекти"=>"\uE8B7","Версии"=>"\uE81C","База знания"=>"\uE8F1","График"=>"\uE823","Настройки"=>"\uE713","История"=>"\uE81C","Избери проект"=>"\uE8B7","Копирай отговора"=>"\uE8C8","Запази кода"=>"\uE74E","Редактирай въпроса"=>"\uE70F","Експорт"=>"\uEDE1",_=>""};
 if(glyph!=""&&BackColor!=blue){using var icon=new Font("Segoe MDL2 Assets",16,GraphicsUnit.Pixel);
 TextRenderer.DrawText(g,glyph,icon,new Rectangle(4,0,25,Height),Enabled?blue:muted,TextFormatFlags.VerticalCenter|TextFormatFlags.HorizontalCenter);
 using var small=F(14);TextRenderer.DrawText(g,Text,small,new Rectangle(30,0,Width-30,Height),Enabled?ink:muted,TextFormatFlags.VerticalCenter);return;}
 TextRenderer.DrawText(g,Text,Font,ClientRectangle,Enabled?ForeColor:muted,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix);
 if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(g,new Rectangle(4,4,Width-8,Height-8));
 }}
 static Button Btn(string t)=>new Key{Text=t};
 Button keysAttach=null!,removePhoto=null!;
 Panel welcome=new QuietPanel(){Dock=DockStyle.Fill};
 ToolTip tips=new();
 
 static void PaintAuto(Graphics g,int w,int h,bool selected,bool hot,bool header,string detail){
    var violet=Color.FromArgb(110,48,217);
    var r=new Rectangle(2,2,w-5,h-5);
    using var fill=new System.Drawing.Drawing2D.LinearGradientBrush(r,Color.FromArgb(247,241,255),hot?Color.FromArgb(225,213,255):Color.FromArgb(240,234,255),0f);
    if(selected||hot){
        using var glow=new Pen(Color.FromArgb(38,148,77,255),4);
        using var border=new Pen(Color.FromArgb(hot?222:145,139,73,239),1.3f);
        g.DrawRoundedRectangle(glow,r,new Size(13,13));
        g.FillRoundedRectangle(fill,r,new Size(13,13));
        g.DrawRoundedRectangle(border,r,new Size(13,13));
    }
    int x=header?24:21,y=h/2;
    for(int i=14;i>5;i-=2){
        using var aura=new SolidBrush(Color.FromArgb(19,163,91,255));
        g.FillEllipse(aura,x-i,y-i,2*i,2*i);
    }
    void Spark(int a,int b,int size){
        using var brush=new System.Drawing.Drawing2D.LinearGradientBrush(new Point(a,b-size),new Point(a,b+size),Color.FromArgb(173,98,255),Color.FromArgb(97,32,214));
        int k=Math.Max(1,size/3);
        g.FillPolygon(brush,new Point[]{new(a,b-size),new(a+k,b-k),new(a+size,b),new(a+k,b+k),new(a,b+size),new(a-k,b+k),new(a-size,b),new(a-k,b-k)});
    }
    Spark(x-1,y+1,11);Spark(x+8,y-7,5);
    using var face=F(16,true);using var sub=F(13,true);
    var flags=TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.NoPadding|TextFormatFlags.EndEllipsis;
    TextRenderer.DrawText(g,AutoId,face,new Rectangle(x+21,0,52,h),violet,flags);
    TextRenderer.DrawText(g,header?detail:"По задача",sub,new Rectangle(x+76,0,w-x-108,h),Color.FromArgb(114,67,177),flags);
    using var mark=new Pen(violet,2.1f){StartCap=System.Drawing.Drawing2D.LineCap.Round,EndCap=System.Drawing.Drawing2D.LineCap.Round,LineJoin=System.Drawing.Drawing2D.LineJoin.Round};
    if(header)g.DrawLines(mark,new Point[]{new(w-24,y-2),new(w-19,y+3),new(w-14,y-2)});
    else if(selected)g.DrawLines(mark,new Point[]{new(w-24,y),new(w-20,y+4),new(w-13,y-4)});
 }
 static string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LocalPilot");
 string prefs=Path.Combine(root,"settings.json");
 string preferred="";
 void Remember(){
 try{Directory.CreateDirectory(root);LocalStore.Write(prefs,new{sidebarHidden,city=homeCity,searchEngine=engine.Id,model=model.SelectedItem as string??preferred,lastManual,history89=true,save=save.Checked,last=save.Checked?Path.GetFileName(current):null});}
 catch(Exception ex){status.Text=ex.Message;}
 }
 void Restore(){
 if(!File.Exists(prefs))return;
 try{var j=JsonNode.Parse(File.ReadAllText(prefs))!;UseEngine(EngineNamed(j["searchEngine"]?.ToString())??engines[0]);homeCity=j["city"]?.ToString()??"";preferred=j["model"]?.ToString()??"";lastManual=j["lastManual"]?.ToString()??"";
 sidebarHidden=j["sidebarHidden"]?.GetValue<bool>()??false;strip.Visible=!sidebarHidden;
 save.Checked=j["history89"]==null||j["save"]?.GetValue<bool>()==true;
 var file=Path.Combine(archive,Path.GetFileName(j["last"]?.ToString()??""));
 if(save.Checked&&File.Exists(file)){
 history=ReadChat(file);current=file;
 RestoreBuild();ResetFeed();foreach(var t in history)Replay(t);
 }}catch(Exception ex){Say("НАСТРОЙКИ",ex.Message);}
 }
 string dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),"LocalPilot");
 
 record Turn(string role,string content,Snapshot? Plan=null,string? BuiltExe=null,string? Document=null,bool KnowledgeOnly=false,string? MemoryScope=null);
 void Replay(Turn t){if(t.role=="assistant"&&t.Document!=null)replayedDocument=t.Document;if(t.Plan!=null)Post(new{kind="plan",key=Guid.NewGuid().ToString("N"),plan=t.Plan,done=true});Say(t.role=="user"?"ТИ":"LocalPilot",t.content,exe:TurnExe(t),document:t.Document);}
 string? photo;
 FlowLayoutPanel strip=new(){Dock=DockStyle.Bottom,Height=54,AutoScroll=true,WrapContents=false};
 CheckBox save=new(){Text="Пази чата",AutoSize=true,Checked=true};
 string archive=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LocalPilot","Chats");
 string? current;
 void Persist(){
 if(!save.Checked)return;
 current??=Path.Combine(archive,unsavedChat);
 LocalStore.Write(current,history);
 if(book!=null){book.Chat=Path.GetFileName(current);SaveBook();}RememberThread();Remember();
 }
 List<Turn> history=new();
 CancellationTokenSource? active;
 [STAThread] static void Main(string[] args){
 if(args is ["--document-write",var writeExt]){DocumentWorker(writeExt,true);return;}
 if(args is ["--document-read",var ext]){DocumentWorker(ext);return;}
 ApplicationConfiguration.Initialize();
 if(args is ["--scheduled",var scheduledId]){if(Guid.TryParseExact(scheduledId,"N",out var routineId))RunScheduledWorker(routineId);return;}
 if(args is ["--diagnostics"]){using var report=new DiagnosticReport();Application.Run(report);return;}
 if(args is ["--verify-install",var expected]){
     Environment.ExitCode=1;
     try{
         if(InstalledVersion.ToString(3)!=expected)return;
         using var window=new Form();
         using var icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
         using var key=typeof(Pilot).Assembly.GetManifestResourceStream("update.pub");
         if(window.Handle==IntPtr.Zero || icon==null || key==null || key.Length<1)return;
         if(Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText("class Test {}").GetDiagnostics().Any())return;
         if(string.IsNullOrEmpty(Microsoft.Web.WebView2.Core.CoreWebView2Environment.GetAvailableBrowserVersionString()))return;
         Environment.ExitCode=0;
     }catch(Exception e){Console.Error.WriteLine(e.Message);}
     return;
 }
 if(args.Contains("--webtest")){try{var hits=Task.Run(()=>BingFeed("София България",default)).GetAwaiter().GetResult();File.WriteAllLines("search.txt",hits.Select(h=>h.ToString()));}catch(Exception e){File.WriteAllText("search.txt",e.Message);}return;}
 if(args.Contains("--test")){Task.Run(Test).GetAwaiter().GetResult();return;}
 if(args.Contains("--buildcheck")){
 var q=args[2];try{if(!WantsExe(q))throw new Exception("route");var path=Task.Run(()=>BuildProgram(q,args[1],Environment.CurrentDirectory,default,m=>File.AppendAllText("compilecheck.txt",m+"\n"))).GetAwaiter().GetResult();File.WriteAllText("built.txt",path);}catch(Exception e){File.WriteAllText("built.txt",e.ToString());}return;}
 if(args.Contains("--sidecheck")){
 root=Path.Combine(Environment.CurrentDirectory,"SideTest");using var f=new Pilot();f.Shown+=async(_,_)=>{
 await Task.Delay(900);f.OpenBrowser();await Task.Delay(1200);
 var report=f.split.Panel1.Width+" "+f.split.Panel2.Width+" "+f.browserForm!.Width;
 using(var bmp=new Bitmap(f.Width,f.Height)){f.DrawToBitmap(bmp,new Rectangle(0,0,f.Width,f.Height));bmp.Save("side.png");}
 f.Size=f.MinimumSize;f.split.SplitterDistance=390;
 var start=f.browserForm.Controls.OfType<Panel>().First(p=>p.Dock==DockStyle.Fill);
 var center=start.Controls[0];center.Controls.OfType<TextBox>().First().Text="example.com";
 center.Controls.OfType<Button>().First(b=>b.Text=="→").PerformClick();for(int i=0;i<40&&f.view?.CoreWebView2?.DocumentTitle!="Example Domain";i++)await Task.Delay(300);
 f.split.Panel1Collapsed=true;f.Side(false);f.OpenBrowser();
 File.WriteAllText("side.txt",report+" "+f.view?.CoreWebView2?.DocumentTitle+" "+f.view?.Visible);f.Close();};Application.Run(f);return;}
 if(args.Contains("--feed")){
 root=Path.Combine(Environment.CurrentDirectory,"CheckFeed");using var f=new Pilot();
 f.Shown+=async(_,_)=>{
 for(int i=0;i<60&&!f.ready;i++)await Task.Delay(150);
 f.Say("LocalPilot","Можеш да прикачиш снимка и да зададеш въпрос за нея.");
 f.Say("ТИ","Как изглежда логото на LocalPilot?",Convert.ToBase64String(File.ReadAllBytes("icon.png")));
 f.Say("Gemma 4","",null,"Подготовка за 8 сек.");f.Post(new{kind="chunk",text="Логото е пръстен от преплетени линии със светъл център.\\n\\n**Цветовете преминават от синьо към лилаво.**".Replace("\\n","\n")});f.Post(new{kind="end"});
 await Task.Delay(650);using var stream=File.Create("feed.png");await f.chat.CoreWebView2.CapturePreviewAsync(Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png,stream);f.Close();};Application.Run(f);return;}
 if(args.Contains("--browsercheck")){
 root=Path.Combine(Environment.CurrentDirectory,"CheckProfile3");
 using var f=new Pilot();f.Shown+=async(_,_)=>{
 await Task.Delay(1500);f.OpenBrowser("https://example.com/");
 for(int i=0;i<60&&f.view?.CoreWebView2?.DocumentTitle!="Example Domain";i++)await Task.Delay(500);
 var check=f.browserForm!.Controls.OfType<Panel>().SelectMany(panel=>panel.Controls.OfType<Button>()).First(b=>b.Text=="Попитай AI");
 var field=check.Parent!.Controls.OfType<Panel>().First().Controls.OfType<TextBox>().First();
 field.Text="Отговори само със заглавието на страницата на английски.";check.PerformClick();
 for(int i=0;i<200&&!check.Enabled;i++)await Task.Delay(500);
 File.WriteAllText("responsecheck.txt",f.browserForm.Controls.OfType<RichTextBox>().FirstOrDefault()?.Text);f.Close();};Application.Run(f);return;}
 if(args.Contains("--chatcheck")){
 using var f=new Pilot();f.Show();var watch=Stopwatch.StartNew();
 while(f.model.SelectedIndex<0&&watch.Elapsed.TotalSeconds<15){Application.DoEvents();Thread.Sleep(10);}
 int index=f.model.FindString("gemma4");if(index>=0)f.model.SelectedIndex=index;
 f.input.Text="какво е времето днес";f.send.PerformClick();f.input.Text="София";f.send.PerformClick();
 while(f.active!=null&&watch.Elapsed.TotalSeconds<120){Application.DoEvents();Thread.Sleep(10);}
 File.WriteAllText("reply.txt",f.log.Text);using var snap=new Bitmap(600,180);f.log.DrawToBitmap(snap,new Rectangle(0,0,600,180));snap.Save("reply.png");return;}
 if(args.Contains("--preview")){using var f=new Pilot();f.Show();for(int i=0;i<60;i++){Application.DoEvents();Thread.Sleep(10);}File.WriteAllText("model.txt",f.model.Text);void Snap(string n){using var bmp=new Bitmap(f.Width,f.Height);f.DrawToBitmap(bmp,new Rectangle(0,0,f.Width,f.Height));bmp.Save(n+".png");}Snap("home");f.picker.PerformClick();Application.DoEvents();if(f.modelsMenu.Items.Count>1)f.modelsMenu.Items[1].PerformClick();f.modelsMenu.Close();Application.DoEvents();using(var crop=new Bitmap(252,44)){f.picker.DrawToBitmap(crop,f.picker.ClientRectangle);crop.Save("picker.png");}File.WriteAllText("selected.txt",f.model.Text);f.picker.PerformClick();Application.DoEvents();var menu=f.modelsMenu;using(var shot=new Bitmap(Math.Max(252,menu.Width),menu.Height+48)){using(var g=Graphics.FromImage(shot))g.Clear(Color.White);f.picker.DrawToBitmap(shot,f.picker.ClientRectangle);menu.DrawToBitmap(shot,new Rectangle(0,48,menu.Width,menu.Height));shot.Save("menu.png");}menu.Close();f.Size=f.MinimumSize;f.Say("ТИ","Здравей!");f.Say("LocalPilot","Как мога да помогна?");Application.DoEvents();Snap("chat");return;}
 using var diagnostics=new Diagnostics();
 try{
 using var appWindow=new Pilot();if(args is ["--project",var startProject]&&PilotProject(startProject)){appWindow.ClearChat();appWindow.TrackFolder(startProject);appWindow.OpenBook(appWindow.book!);}appWindow.EnableUpdates();Application.Run(appWindow);
 }catch(Exception e){Diagnostics.Error("fatal",e);throw;}
 }
 public Pilot(){
 Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);LayoutUI();
 LoadAgents();InitResources();InitAssignments();Shown+=async(_,_)=>{await Task.WhenAll(BuildFeed(),LoadModels());if(!IsDisposed)detect.Start();}; reload.Click+=async(_,_)=>await LoadModels();
 reset.Click+=(_,_)=>{Detach();RefreshThreads();};
 folder.Click+=(_,_)=>ChooseProject();
 send.Click+=async(_,_)=>await Run();
 input.TextChanged+=(_,_)=>{if(!recalling)EndRecall();};
 input.KeyDown+=async(_,e)=>{if(RecallMessage(e))return;PastePicture(e,Clipboard.GetDataObject);if(e.KeyCode==Keys.Enter&&!e.Shift){e.SuppressKeyPress=true;if(active==null)await Run();}};
 FormClosing+=(_,_)=>{Remember();active?.Cancel();};ClearChat();Restore();ResumeStartup();InitThreads();InitContext();InitUsage();InitSchedules();
 }
 void ClearChat(){book=null;MemoryButtons();ForgetBuild();Revoke(false);ResetMonitor();waitingCity=false;current=null;unsavedChat=FreshChat();ClearAttachment();input.Clear();history.Clear();ResetFeed();status.Text="Enter изпраща    ·    Shift + Enter за нов ред    ·    Ctrl + K за инструменти";chat.Visible=false;log.Visible=false;welcome.Visible=true;}

 Task LoadModels()=>RefreshProfiles(true);
 static string Duration(Stopwatch t)=>"Подготовка за "+(t.Elapsed.TotalMinutes>=1?((int)t.Elapsed.TotalMinutes)+" мин. ":"")+Math.Max(1,t.Elapsed.Seconds)+" сек.";

 string? Act(string a,string file,string content){
 string path=dir;
 if(a is "read" or "write"){
 if(!System.Text.RegularExpressions.Regex.IsMatch(file,@"\A[\p{L}\d_. -]+\.(html|css|js|ts|json|cs|py|md|txt|svg|jsx|tsx|cpp|java|go|rs|xml|sql)\z"))throw new Exception("Разрешени са само текстови файлове с просто име.");
 path=Path.Combine(dir,file);
 if(File.Exists(path)&&new FileInfo(path).LinkTarget!=null)throw new Exception("Връзка към друг файл.");
 }
 var label=a switch{"read"=>"Прочит и изпращане към модела","write"=>File.Exists(path)?"ЗАМЯНА на съществуващ файл":"Нов файл","list"=>"Списък с файлове към модела","folder"=>"Отваряне на папката","calculator"=>"Калкулатор","notepad"=>"Бележник",_=>throw new Exception(a)};
 bool replace=label.StartsWith("ЗАМЯНА");
 var title=a switch{"write"=>replace?"Да заменя ли файла?":"Да запазя ли новия файл?","read"=>"Да прочета ли файла?","list"=>"Да прегледам ли папката?","folder"=>"Да отворя ли папката?",_=>"Да отворя ли "+label+"?"};
 var description=a switch{"write"=>replace?"Новият код ще замени текущото съдържание на файла.":"Прегледай съдържанието, преди да го запазиш.","list"=>"Моделът ще получи имената на до 100 файла.","read"=>"Съдържанието ще бъде изпратено към локалния модел.",_=>"Разрешението важи само за това действие."};
 if(!AskUser(replace?Notice.Replace:a=="write"?Notice.Write:Notice.Access,title,description,replace?"Замени файла":a=="write"?"Запази файла":"Разреши веднъж",a is "calculator" or "notepad"?"":path,a=="write"?content:null))return null;
 if(a=="list")return string.Join("\n",Directory.EnumerateFiles(dir).Take(100).Select(Path.GetFileName));
 if(a=="read"){if(new FileInfo(path).Length>40000)throw new Exception("Файлът е над 40 KB.");return File.ReadAllText(path);}
 if(a=="write"){var tmp=Path.Combine(dir,Guid.NewGuid().ToString());File.WriteAllText(tmp,content);File.Move(tmp,path,label.StartsWith("ЗАМЯНА"));return "Записан "+file;}
 if(a=="folder")Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),"\""+dir+"\"");
 else Process.Start(Path.Combine(Environment.SystemDirectory,a=="calculator"?"calc.exe":"notepad.exe"));
 return "Стартирано "+label;
 }
 static async Task Test(){
 try{File.WriteAllText("stream.txt",await Ask("qwen2.5-coder:14b",[new{role="user",content="Reply only OK"}],false,default,x=>{}));File.WriteAllText("agent.txt",await Ask("qwen2.5-coder:14b",[new{role="user",content="Return answer OK and action done with empty file and content."}],true,default));}
 catch(Exception e){File.WriteAllText("error2.txt",e.Message);}
 }
}

















