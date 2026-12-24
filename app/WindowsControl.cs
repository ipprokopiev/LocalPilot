using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

partial class Pilot {
    enum PcOp { Panel, Windows, Launch, Focus, Minimize, Maximize, Restore, Left, Right, Pair, NextScreen, Close,
        Inspect, Press, Select, Check, Uncheck, Read, Fill, Transfer }
    sealed record PcCommand(PcOp Op,string Target="",string Value="");
    static readonly Dictionary<PcOp,string> pcLabels=new(){
        [PcOp.Windows]="Отворени прозорци",[PcOp.Launch]="Стартирай приложение",
        [PcOp.Focus]="Покажи отпред",[PcOp.Minimize]="Минимизирай",[PcOp.Maximize]="Максимизирай",
        [PcOp.Restore]="Възстанови",[PcOp.Left]="Лява половина",[PcOp.Right]="Дясна половина",
        [PcOp.Pair]="Един до друг",[PcOp.NextScreen]="Следващ монитор",[PcOp.Close]="Затвори прозореца",
        [PcOp.Inspect]="Виж елементите",[PcOp.Press]="Натисни бутон",[PcOp.Select]="Избери елемент",
        [PcOp.Check]="Постави отметка",[PcOp.Uncheck]="Махни отметка",[PcOp.Read]="Прочети поле",
        [PcOp.Fill]="Попълни поле",[PcOp.Transfer]="Прехвърли текст"
    };
    static readonly Dictionary<string,string> windowsApps=new(){
        ["Бележник"]="notepad.exe",["Калкулатор"]="calc.exe",["Paint"]="mspaint.exe",["Файлов мениджър"]="explorer.exe"
    };
    static string? KnownApp(string input)=>input.Trim().ToLowerInvariant() switch{
        "бележник" or "бележника" or "notepad"=>"Бележник",
        "калкулатор" or "калкулатора" or "calculator" or "calc"=>"Калкулатор",
        "paint" or "пейнт"=>"Paint",
        "файлов мениджър" or "explorer" or "file explorer" or "файловия мениджър"=>"Файлов мениджър",_=>null};
    static string PcText(string input)=>Regex.Replace(input.Trim(),@"(?i)^(?:/pc\b|pc/|/рс\b|рс/|(?:компютър|управление на pc)\s*[:,])","").Trim();
    static PcCommand? NativeCommand(string input){
        var s=PcText(input);
        if(s.Length==0||Regex.IsMatch(s,@"(?i)^(?:помощ|windows)$"))return new(PcOp.Panel);
        if(Regex.IsMatch(s,@"(?i)^(?:прозорци|списък с прозорци|(?:покажи|изброй) (?:отворените )?прозорци(?:те)?)$"))return new(PcOp.Windows);
        if(Regex.IsMatch(s,@"(?i)^стартирай приложение$"))return new(PcOp.Launch);
        var app=Regex.Match(s,@"(?i)^(?:стартирай|отвори|пусни|launch|open)\s+(.+)$");
        if(app.Success&&KnownApp(Clean(app.Groups[1].Value)) is string key)return new(PcOp.Launch,"",key);
        if(Regex.IsMatch(s,@"(?i)^подреди (?:два |двата )?(?:прозореца|прозорците|прозорци)(?: един до друг)?$|^един до друг$"))return new(PcOp.Pair);
        if(Regex.IsMatch(s,@"(?i)^(?:прехвърли|копирай) текст(?:а)?(?: между (?:два )?прозореца)?$"))return new(PcOp.Transfer);
        var m=Regex.Match(s,@"(?i)^(минимизирай|свий|максимизирай|увеличи|възстанови|активирай|покажи отпред|затвори|премести наляво|премести надясно|премести на следващия монитор|наляво|надясно)(?:\s+(.+))?$");
        if(m.Success){
            var kind=m.Groups[1].Value.ToLowerInvariant() switch{
                "минимизирай" or "свий"=>PcOp.Minimize,"максимизирай" or "увеличи"=>PcOp.Maximize,
                "възстанови"=>PcOp.Restore,"затвори"=>PcOp.Close,"премести наляво" or "наляво"=>PcOp.Left,
                "премести надясно" or "надясно"=>PcOp.Right,"премести на следващия монитор"=>PcOp.NextScreen,_=>PcOp.Focus
            };
            return new(kind,Clean(Regex.Replace(m.Groups[2].Value,@"(?i)^прозореца?(?: на)?(?:\s+|$)","")));
        }
        m=Regex.Match(s,@"(?i)^(?:покажи|виж) (?:контролите|елементите)(?: в (.+))?$");
        if(m.Success)return new(PcOp.Inspect,Clean(m.Groups[1].Value));
        var tab=Regex.Match(s,@"(?i)^(?:избери|отвори|премини на) раздел (\d{1,3})$");
        if(tab.Success)return new(PcOp.Select,"Раздел "+tab.Groups[1].Value);
        if(Regex.IsMatch(s,@"(?i)^попълни поле(?:то)?$"))return new(PcOp.Fill);
        m=Regex.Match(s,@"(?i)^попълни (?:поле(?:то)? )?[„""](.+?)[“”""] (?:с|със) [„""](.+?)[“”""]$");
        if(m.Success)return new(PcOp.Fill,m.Groups[1].Value,m.Groups[2].Value);
        m=Regex.Match(s,@"(?i)^(натисни бутон(?:а)?|избери елемент|постави отметка|махни отметка|прочети поле(?:то)?)(?:\s+(.+))?$");
        if(m.Success){
            var op=m.Groups[1].Value.Split(' ')[0].ToLowerInvariant() switch{
                "натисни"=>PcOp.Press,"избери"=>PcOp.Select,"постави"=>PcOp.Check,"махни"=>PcOp.Uncheck,_=>PcOp.Read};
            return new(op,Clean(m.Groups[2].Value));
        }
        return null;
    }
    static partial class WindowTests {
        [DllImport("user32.dll")] static extern bool ShowWindowAsync(nint hwnd,int command);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(nint hwnd);
        [DllImport("user32.dll")] static extern nint GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool IsZoomed(nint hwnd);
        [DllImport("user32.dll")] static extern bool SetWindowPos(nint hwnd,nint after,int x,int y,int width,int height,uint flags);
        [DllImport("user32.dll",EntryPoint="PostMessageW")] static extern bool RequestClose(nint hwnd,uint message,nint w,nint l);
        public static bool Minimized(DesktopTarget t)=>IsIconic(t.Handle);
        public static void CheckTarget(DesktopTarget target,CancellationToken ct){
            ct.ThrowIfCancellationRequested();
            if(!Belongs(target,target.Handle)||!IsWindowEnabled(target.Handle)||Title(target.Handle)!=target.Title)
                throw new IOException("Прозорецът е променен, затворен или блокиран. Избери го отново.");
        }
        public static Rectangle BoundsOf(DesktopTarget t){
            if(!GetWindowRect(t.Handle,out var r))throw new IOException("Липсва прозорец.");
            return Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom);
        }
        public static Rectangle Placement(Rectangle area,PcOp op){
            int left=area.Width/2;
            return op switch{
                PcOp.Left=>new(area.X,area.Y,left,area.Height),
                PcOp.Right=>new(area.X+left,area.Y,area.Width-left,area.Height),
                _=>area
            };
        }
        public static async Task<string> Manage(DesktopTarget t,PcOp op,CancellationToken ct,Rectangle? area=null){
            CheckTarget(t,ct);
            var h=t.Handle;
            async Task WaitFor(Func<bool> ready){
                for(int i=0;i<30;i++){
                    await Task.Delay(60,ct);
                    CheckTarget(t,ct);
                    if(ready())return;
                }
                throw new IOException("Windows не потвърди промяната. Провери прозореца. Не повторих действието.");
            }
            if(op==PcOp.Close){
                if(!RequestClose(h,0x10,0,0))throw new IOException("Windows отказа затварянето.");
                for(int i=0;i<15;i++){
                    await Task.Delay(80,ct);
                    if(!Belongs(t,h))return "Прозорецът е затворен.";
                    if(!IsWindowEnabled(h))break;
                }
                throw new IOException("Прозорецът остава отворен. Провери дали приложението чака потвърждение за запис.");
            }
            if(op==PcOp.Minimize){ShowWindowAsync(h,6);await WaitFor(()=>IsIconic(h));return "Прозорецът е минимизиран.";}
            if(op==PcOp.Maximize){ShowWindowAsync(h,3);await WaitFor(()=>IsZoomed(h)&&!IsIconic(h));return "Прозорецът е максимизиран.";}
            if(op==PcOp.NextScreen){
                var screens=Screen.AllScreens;
                if(screens.Length<2)throw new IOException("Windows открива само един монитор.");
                int index=Array.FindIndex(screens,s=>s.DeviceName==Screen.FromHandle(h).DeviceName);
                area=screens[(index+1)%screens.Length].WorkingArea;
            }
            if(IsIconic(h)||IsZoomed(h)&&op!=PcOp.Focus){
                ShowWindowAsync(h,9);await WaitFor(()=>!IsIconic(h)&&(op==PcOp.Focus||!IsZoomed(h)));
            }
            if(op==PcOp.Focus){SetForegroundWindow(h);await WaitFor(()=>GetForegroundWindow()==h);return "Прозорецът е на преден план.";}
            if(op==PcOp.Restore)return "Прозорецът е в нормален размер.";
            if(op is not (PcOp.Left or PcOp.Right or PcOp.NextScreen))throw new IOException("Неподдържано действие.");
            var box=Placement(area??Screen.FromHandle(h).WorkingArea,op);
            if(op==PcOp.NextScreen){
                var old=BoundsOf(t);
                box.Size=new Size(Math.Min(old.Width,box.Width),Math.Min(old.Height,box.Height));
            }
            CheckTarget(t,ct);
            if(!SetWindowPos(h,0,box.X,box.Y,box.Width,box.Height,0x4014))throw new IOException("Не успях да преместя прозореца.");
            await WaitFor(()=>{
                var r=BoundsOf(t);
                return Math.Abs(r.Left-box.Left)<=10&&Math.Abs(r.Top-box.Top)<=10&&Math.Abs(r.Right-box.Right)<=10&&Math.Abs(r.Bottom-box.Bottom)<=10;
            });
            return $"Проверена позиция • {box.Width} × {box.Height} при ({box.X}, {box.Y}).";
        }
    }
}
