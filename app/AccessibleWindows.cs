using System.Windows.Automation;
using System.Text.RegularExpressions;

partial class Pilot {
    sealed record PcElement(int Number,string Identity,string Kind,string Name,bool Writable,nint Tabs=0,int TabIndex=-1){
        public override string ToString()=>$"{Number}.  {Kind}  ·  {(Name==""?"без име":Name)}";
    }
    static partial class WindowTests {
        static int TabMessage(DesktopTarget t,nint h,uint message,int index,CancellationToken ct){
            CheckTarget(t,ct);
            if(!Belongs(t,h)||!IsWindowEnabled(h)||!ClassOf(h).Contains("SYSTABCONTROL32")||
                Send(h,message,index,0,2,850,out var result)==0)throw new IOException("Разделите вече не са достъпни.");
            return (int)result;
        }
        static readonly Dictionary<ControlType,string> accessibleTypes=new(){
            [ControlType.Button]="Бутон",[ControlType.Edit]="Поле",[ControlType.Document]="Документ",
            [ControlType.CheckBox]="Отметка",[ControlType.TabItem]="Раздел",[ControlType.ListItem]="Ред",
            [ControlType.RadioButton]="Опция",[ControlType.MenuItem]="Меню",[ControlType.TreeItem]="Възел"
        };
        static List<(PcElement Item,AutomationElement Element)> InspectUi(DesktopTarget t,CancellationToken ct){
            CheckTarget(t,ct);Validate(t);
            var root=AutomationElement.FromHandle(t.Handle);
            var match=new AndCondition(new PropertyCondition(AutomationElement.ProcessIdProperty,(int)t.Pid),
                new OrCondition(accessibleTypes.Keys.Select(type=>(Condition)new PropertyCondition(AutomationElement.ControlTypeProperty,type)).ToArray()));
            var result=new List<(PcElement,AutomationElement)>();
            foreach(AutomationElement el in root.FindAll(TreeScope.Descendants,match)){
                ct.ThrowIfCancellationRequested();
                if(el.Current.IsPassword||!el.Current.IsEnabled||el.Current.IsOffscreen)continue;
                var kind=accessibleTypes[el.Current.ControlType];
                var key=string.Join(".",el.GetRuntimeId())+"|"+el.Current.AutomationId;
                bool writable=kind=="Поле"&&el.TryGetCurrentPattern(ValuePattern.Pattern,out var value)&&!((ValuePattern)value).Current.IsReadOnly;
                var name=el.Current.Name.Trim().Replace("&","");
                if(kind is "Поле" or "Документ"&&name.Length>90)name="";
                if(Regex.IsMatch(name+" "+el.Current.AutomationId,@"(?i)passw|passcode|secret|cvv|парол|пин код|номер на карта|\botp\b"))continue;
                result.Add((new(result.Count+1,key,kind,Clip(name,100),writable),el));
                if(result.Count>=150)break;
            }
            // Some WinForms providers only expose the selected tab through UI Automation.
            var tabs=new List<nint>();
            EnumChildWindows(t.Handle,(h,_)=>{
                if(Belongs(t,h)&&IsWindowEnabled(h)&&ClassOf(h).Contains("SYSTABCONTROL32"))tabs.Add(h);
                return tabs.Count<10;
            },0);
            foreach(var h in tabs){
                var count=TabMessage(t,h,0x1304,0,ct);
                if(count is <2 or >100)continue;
                for(int i=0;i<count&&result.Count<150;i++){
                    var name="Раздел "+(i+1)+(tabs.Count==1?"":" · група "+(tabs.IndexOf(h)+1));
                    result.Add((new(result.Count+1,$"tabs:{h}:{count}:{i}","Раздел",name,false,h,i),root));
                }
            }
            CheckTarget(t,ct);return result;
        }
        static async Task<T> UiCall<T>(Func<CancellationToken,T> call,CancellationToken ct){
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(7));
            try{return await Task.Run(()=>call(timeout.Token),timeout.Token).WaitAsync(timeout.Token);}
            catch(OperationCanceledException)when(!ct.IsCancellationRequested){throw new IOException("Приложението не отговори навреме. Провери състоянието му преди нов опит.");}
            catch(ElementNotAvailableException){throw new IOException("Елементът вече не е наличен.");}
        }
        public static Task<List<PcElement>> ControlsFor(DesktopTarget t,CancellationToken ct)=>
            UiCall(token=>InspectUi(t,token).Select(x=>x.Item).ToList(),ct);
        public static bool Suitable(PcElement item,PcOp op)=>op switch{
            PcOp.Press=>item.Kind is "Бутон" or "Меню",
            PcOp.Select=>item.Kind is "Раздел" or "Ред" or "Възел" or "Опция",
            PcOp.Check or PcOp.Uncheck=>item.Kind=="Отметка",
            PcOp.Read=>item.Kind is "Поле" or "Документ",
            PcOp.Fill=>item.Writable,
            _=>false
        };
        static AutomationElement ResolveUi(DesktopTarget target,PcElement item,PcOp op,CancellationToken ct){
            var found=InspectUi(target,ct).SingleOrDefault(x=>x.Item==item);
            if(found.Element==null||!Suitable(item,op)||found.Element.Current.IsPassword||found.Element.Current.ProcessId!=target.Pid)
                throw new IOException("Избраният елемент вече не съвпада. Спирам преди действието.");
            CheckTarget(target,ct);
            return found.Element;
        }
        public static Task<string> UseControl(DesktopTarget t,PcElement item,PcOp op,string text,CancellationToken ct,bool foreground=false)=>UiCall(token=>{
            var el=ResolveUi(t,item,op,token);
            void Guard(){
                CheckTarget(t,token);
                if(foreground&&!DemoFocused(t))throw BadChange("Прозорецът вече не е на преден план.");
                if(el.Current.IsPassword||!el.Current.IsEnabled||el.Current.IsOffscreen)throw new IOException("Недостъпен елемент.");
                token.ThrowIfCancellationRequested();
            }
            if(op==PcOp.Read){
                Guard();
                var content=el.TryGetCurrentPattern(TextPattern.Pattern,out var read)?((TextPattern)read).DocumentRange.GetText(4097):
                    el.TryGetCurrentPattern(ValuePattern.Pattern,out var val)?((ValuePattern)val).Current.Value:throw new IOException("Няма поддържан достъп до текст.");
                if(content.Length>4096)throw new IOException("Текстът е над 4096 знака. Не е прехвърлена непълна стойност.");
                return content;
            }
            if(op==PcOp.Fill&&el.TryGetCurrentPattern(ValuePattern.Pattern,out var write)){
                var field=(ValuePattern)write;
                if(text.Length is 0 or >4096||text.Any(c=>char.IsControl(c)&&c is not ('\n' or '\r' or '\t')))throw new IOException("Неподходящ текст.");
                Guard();
                if(field.Current.IsReadOnly||field.Current.Value!="")throw new IOException("Полето трябва да е празно и достъпно за писане.");
                token.ThrowIfCancellationRequested();field.SetValue(text);
                if(field.Current.Value.ReplaceLineEndings()!=text.ReplaceLineEndings())throw new IOException("Текстът в полето се различава. Не повторих действието.");
                return "Потвърден текст в полето • "+text.Length+" знака.";
            }
            if(op is PcOp.Check or PcOp.Uncheck&&el.TryGetCurrentPattern(TogglePattern.Pattern,out var check)){
                var toggle=(TogglePattern)check;
                var expected=op==PcOp.Check?ToggleState.On:ToggleState.Off;
                if(toggle.Current.ToggleState!=expected){Guard();toggle.Toggle();}
                if(toggle.Current.ToggleState!=expected)throw new IOException("Отметката е в друго състояние. Провери прозореца.");
                return op==PcOp.Check?"Отметката е поставена.":"Отметката е изключена.";
            }
            if(op==PcOp.Select&&item.Tabs!=0){
                int current=TabMessage(t,item.Tabs,0x130b,0,token);
                if(current!=item.TabIndex)TabMessage(t,item.Tabs,0x1330,item.TabIndex,token);
                if(TabMessage(t,item.Tabs,0x130b,0,token)!=item.TabIndex)throw new IOException("Приложението не потвърди смяната на раздела.");
                return "Потвърден избор • "+item.Name;
            }
            if(op==PcOp.Select&&el.TryGetCurrentPattern(SelectionItemPattern.Pattern,out var select)){
                var entry=(SelectionItemPattern)select;
                if(!entry.Current.IsSelected){Guard();entry.Select();}
                if(!entry.Current.IsSelected)throw new IOException("Изборът не е потвърден.");
                return "Изборът е потвърден.";
            }
            if(op==PcOp.Press&&el.TryGetCurrentPattern(InvokePattern.Pattern,out var click)){
                if(item.Name==""||SensitiveWebAction(item.Name)||Regex.IsMatch(item.Name,@"(?i)форматирай|изтрий|изпрати|публикувай|плати|delete|pay now"))throw new IOException("Изпълни това действие лично в приложението.");
                Guard();((InvokePattern)click).Invoke();
                return "Изпратих едно натискане. Провери резултата в приложението.";
            }
            throw new IOException("Приложението не предоставя достъп до това действие чрез Windows.");
        },ct);
    }
}
