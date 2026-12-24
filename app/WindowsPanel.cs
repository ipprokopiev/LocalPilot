using System.Diagnostics;
using System.Text.RegularExpressions;

partial class Pilot {
    sealed record PcChoice(PcOp Op,string Label){
        public override string ToString()=>Label;
    }
    T ChooseWindowsItem<T>(string caption,string hint,IEnumerable<T> choices,CancellationToken ct) where T:class{
        var all=choices.ToArray();
        if(all.Length==0)throw new IOException("Няма достъпни елементи за този избор.");
        using var d=new Sheet{Text=caption,Icon=Icon,ClientSize=new(644,492),Font=F(16),BackColor=Color.White,ForeColor=ink};
        var head=new Label{Text=caption,Font=F(21,true),Bounds=new(24,18,590,36)};
        var note=new Label{Text=hint,ForeColor=muted,Bounds=new(25,60,596,45),Font=F(14)};
        var filter=new TextBox{PlaceholderText="Филтрирай по име…",Bounds=new(26,111,590,35)};
        var list=new ListBox{BorderStyle=BorderStyle.None,BackColor=soft,IntegralHeight=false,HorizontalScrollbar=true,
            ItemHeight=29,Bounds=new(26,155,590,251),ForeColor=ink,DrawMode=DrawMode.OwnerDrawFixed};
        list.DrawItem+=(_,e)=>{
            if(e.Index<0)return;
            bool selected=e.State.HasFlag(DrawItemState.Selected);
            using var brush=new SolidBrush(selected?Color.FromArgb(224,235,255):soft);
            e.Graphics.FillRectangle(brush,e.Bounds);
            TextRenderer.DrawText(e.Graphics,list.Items[e.Index].ToString(),list.Font,new Rectangle(10,e.Bounds.Y,566,e.Bounds.Height),selected?blue:ink,
                TextFormatFlags.NoPrefix|TextFormatFlags.EndEllipsis|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine);
        };
        var ok=Btn("Избери");ok.SetBounds(469,427,147,43);ok.DialogResult=DialogResult.OK;ok.BackColor=blue;ok.ForeColor=Color.White;
        var cancel=Btn("Откажи");cancel.SetBounds(334,427,124,43);cancel.DialogResult=DialogResult.Cancel;
        var stop=new Label{Text="Спиране  ·  Ctrl + Alt + F8",ForeColor=muted,Bounds=new(25,438,283,31),Font=F(14)};
        void RefreshItems(){
            list.Items.Clear();
            list.Items.AddRange(all.Where(x=>x.ToString()!.Contains(filter.Text.Trim(),StringComparison.OrdinalIgnoreCase)).ToArray());
            list.SelectedIndex=list.Items.Count==1?0:-1;ok.Enabled=list.SelectedItem!=null;
        }
        list.SelectedIndexChanged+=(_,_)=>ok.Enabled=list.SelectedItem!=null;
        list.DoubleClick+=(_,_)=>{if(ok.Enabled)ok.PerformClick();};
        filter.TextChanged+=(_,_)=>RefreshItems();
        filter.KeyDown+=(_,e)=>{if(e.KeyCode==Keys.Down&&list.Items.Count>0){list.Focus();list.SelectedIndex=0;e.SuppressKeyPress=true;}};
        RefreshItems();d.Controls.AddRange([head,note,filter,list,stop,cancel,ok]);d.AcceptButton=ok;d.CancelButton=cancel;
        if(!DesktopConfirm(d,ct)||list.SelectedItem is not T selected)throw new OperationCanceledException();
        return selected;
    }
    string InputWindowsText(CancellationToken ct){
        using var d=new Sheet{Text="Текст за попълване",Icon=Icon,ClientSize=new(565,298),Font=F(16),BackColor=Color.White};
        var note=new Label{Text="Текст за празно поле · без пароли и лични данни",Bounds=new(22,20,525,38),ForeColor=ink};
        var field=new TextBox{Bounds=new(24,62,516,152),MaxLength=4096,Multiline=true,ScrollBars=ScrollBars.Vertical};
        var next=Btn("Преглед");next.SetBounds(400,233,140,42);next.DialogResult=DialogResult.OK;next.BackColor=blue;next.ForeColor=Color.White;
        var cancel=Btn("Откажи");cancel.SetBounds(260,233,130,42);cancel.DialogResult=DialogResult.Cancel;
        d.Controls.AddRange([note,field,cancel,next]);d.CancelButton=cancel;
        if(!DesktopConfirm(d,ct)||field.Text=="")throw new OperationCanceledException();
        return field.Text;
    }
    DesktopTarget ChooseTarget(string title,string hint,string filter,CancellationToken ct,DesktopTarget? except=null){
        var candidates=WindowTests.Targets(true).Where(t=>t.Handle!=except?.Handle).ToList();
        if(filter!=""){
            var exact=candidates.Where(t=>string.Equals(t.Title,filter,StringComparison.OrdinalIgnoreCase)).ToList();
            candidates=exact.Count>0?exact:candidates.Where(t=>t.Title.Contains(filter,StringComparison.OrdinalIgnoreCase)).ToList();
            if(candidates.Count==0)throw new IOException("Не намирам отворен прозорец с име „"+filter+"“. Използвай /pc прозорци.");
            if(candidates.Count==1)return candidates[0];
        }
        return ChooseWindowsItem(title,hint,candidates,ct);
    }
    async Task<PcElement> ChooseElement(DesktopTarget target,PcOp op,string match,CancellationToken ct){
        desktopStatus="Разпознавам достъпните елементи…";
        var elements=(await WindowTests.ControlsFor(target,ct)).Where(e=>WindowTests.Suitable(e,op)).ToList();
        if(match!=""){
            elements=elements.Where(x=>x.Name.Equals(match,StringComparison.OrdinalIgnoreCase)||"#"+x.Number==match).ToList();
            if(elements.Count==0)throw new IOException("Не намирам достъпен елемент „"+match+"“. Пробвай /pc покажи елементите.");
            if(elements.Count==1)return elements[0];
        }
        return ChooseWindowsItem("Избери елемент",target.Title,elements,ct);
    }
    async Task RunWindowsCommand(PcCommand command,string original,CancellationToken ct){
        var op=command.Op;
        DesktopTarget? first=null;
        if(op==PcOp.Panel){
            var action=ChooseWindowsItem("Windows и приложения","Избери действие. Всичко в този панел работи локално без модел и без снимки.",
                pcLabels.Select(p=>new PcChoice(p.Key,p.Value)),ct);
            op=action.Op;
        }
        if(op==PcOp.Windows){
            first=ChooseTarget("Отворени прозорци","Избери прозорец, след това избери действие.","",ct);
            op=ChooseWindowsItem("Действие за прозореца",first.Title,
                pcLabels.Where(p=>p.Key is not (PcOp.Windows or PcOp.Launch)).Select(p=>new PcChoice(p.Key,p.Value)),ct).Op;
        }
        string label=pcLabels[op];
        live=new(this,"Windows",label);
        live.Mark("pc-target","active","Избор на прозорец или приложение");
        live.Mark("pc-action","todo",label);
        live.Mark("pc-result","todo","Проверка на резултата");
        void Stage(){
            live.Mark("pc-target","ok");live.Start("pc-action");
        }
        void Confirm(string question,string details,string? preview=null){
            desktopStatus="Изчаквам потвърждение";
            using var d=DialogView(Notice.Access,question,details,"Разреши",preview:preview);
            if(!DesktopConfirm(d,ct))throw new OperationCanceledException();
            ct.ThrowIfCancellationRequested();desktopStatus=label;
        }
        void Finish(string message,bool verified=true){
            live.Mark("pc-action","ok");
            live.Mark("pc-result",verified?"ok":"stop",verified?"Потвърден резултат":"Провери в приложението");
            live.Finish(verified?"Готово":"Изпратено");
            Say("LocalPilot",message);
            history.Add(new("user",original));history.Add(new("assistant",message,live.Final));Persist();
        }
        try{
            if(op==PcOp.Launch){
                string app=command.Value==""?ChooseWindowsItem("Стартирай приложение","Избери приложение на Windows.",windowsApps.Keys,ct):command.Value;
                string exe=windowsApps[app];
                string file=Path.Combine(exe=="explorer.exe"?Environment.GetFolderPath(Environment.SpecialFolder.Windows):Environment.SystemDirectory,exe);
                if(!File.Exists(file))throw new IOException("Не открих "+app+" в Windows.");
                Stage();Confirm("Да стартирам ли "+app+"?",file);
                using var process=Process.Start(new ProcessStartInfo(file){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(file)!});
                if(process==null)throw new IOException("Не успях да стартирам приложението.");
                for(int i=0;i<12;i++){
                    await Task.Delay(150,ct);
                    if(WindowTests.Targets().Any(t=>t.Pid==process.Id)){Finish("Отворих "+app+".");return;}
                    if(process.HasExited)break;
                }
                Finish("Изпратих заявка до Windows за стартиране на "+app+". Провери дали се появи прозорец.",false);return;
            }
            bool controls=op>=PcOp.Inspect;
            first??=ChooseTarget(op==PcOp.Transfer?"От кой прозорец?":label,
                controls?"При избор ще прочета имената на видимите елементи само в този прозорец.":"Избери прозорец. Можеш да търсиш по заглавие или номер на процес.",
                controls&&op!=PcOp.Inspect?"":command.Target,ct);
            WindowTests.CheckTarget(first,ct);
            if(!controls){
                var second=op==PcOp.Pair?ChooseTarget("Избери десния прозорец","Вляво ще бъде "+first.Title,"",ct,first):null;
                Stage();
                Confirm(label+"?",first+(second==null?"":"\n"+second)+(op==PcOp.Close?"\nПриложението може да поиска запис. Няма да затварям принудително.":""));
                if(second!=null){
                    WindowTests.CheckTarget(second,ct);
                    var work=Screen.FromHandle(first.Handle).WorkingArea;
                    live.Show("Подреждам левия прозорец…");
                    await WindowTests.Manage(first,PcOp.Left,ct,work);
                    live.Show("Левият прозорец е преместен. Подреждам десния…");
                    try{await WindowTests.Manage(second,PcOp.Right,ct,work);}
                    catch(IOException ex){throw new IOException("Левият прозорец е преместен. За десния • "+ex.Message);}
                    Finish("Проверих позициите на двата прозореца един до друг.");return;
                }
                Finish(await WindowTests.Manage(first,op,ct));return;
            }
            if(WindowTests.Minimized(first))throw new IOException("Възстанови прозореца преди работа с елементи.");
            if(op==PcOp.Inspect){
                Stage();
                if(command.Target!="")Confirm("Да прегледам ли елементите?",first.Title);
                var elements=await WindowTests.ControlsFor(first,ct);
                if(elements.Count==0)throw new IOException("Няма достъпни елементи за управление.");
                using var preview=DialogView(Notice.Info,"Достъпни елементи",first.Title,"Затвори",preview:string.Join("\n",elements));
                DesktopConfirm(preview,ct);ct.ThrowIfCancellationRequested();
                Finish("Открих "+elements.Count+" елемента. Можеш да посочиш име или номер, например /pc натисни бутон #3.");return;
            }
            var part=await ChooseElement(first,op==PcOp.Transfer?PcOp.Read:op,command.Target,ct);
            Stage();
            var value=command.Value;
            if(op is PcOp.Read or PcOp.Transfer){
                Confirm("Да прочета ли текста?",first+"\n"+part+"\nТекстът остава локален и не се добавя в чата.");
                value=await WindowTests.UseControl(first,part,PcOp.Read,"",ct);
                if(op==PcOp.Read){
                    using var preview=DialogView(Notice.Info,"Текст от прозореца",first.Title,"Затвори",preview:value==""?"Празно поле":value);
                    DesktopConfirm(preview,ct);ct.ThrowIfCancellationRequested();
                    Finish("Прочетох "+value.Length+" знака в локалния преглед.");return;
                }
                if(value=="")throw new IOException("Избраното поле е празно.");
                live.Show("Текстът е прочетен. Избери къде да го прехвърля.");
                first=ChooseTarget("В кой прозорец?","Избери друго приложение или прозорец с празно поле.","",ct,first);
                part=await ChooseElement(first,PcOp.Fill,"",ct);op=PcOp.Fill;
            }
            if(op==PcOp.Fill&&value=="")value=InputWindowsText(ct);
            Confirm(label+"?",first+"\n"+part+(op==PcOp.Fill?"\nСамо в празно поле. Приложението може да обработи текста веднага.":""),op==PcOp.Fill?value:null);
            Finish(await WindowTests.UseControl(first,part,op,value,ct),op!=PcOp.Press);
        }catch(OperationCanceledException)when(!ct.IsCancellationRequested){
            live.Finish("Отказано");Say("LocalPilot","Отказано. Не изпълних следващото действие.");
        }
    }
}
