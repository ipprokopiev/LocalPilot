using System.Text.Json;
using System.Text.Json.Nodes;
using System.Net.Http.Json;

partial class Pilot {
    sealed record Usage(DateTimeOffset At,string TaskId,string Chat,string Project,string Model,
        long Input,long Output,long Nanoseconds,int Capacity){
        [System.Text.Json.Serialization.JsonIgnore] public long Total=>Input+Output;
        [System.Text.Json.Serialization.JsonIgnore] public DateTime Day=>At.LocalDateTime.Date;
    }
    // One foreground operation can make several calls on different threads and models.
    static readonly AsyncLocal<UsageScope?> usageScope=new();
    sealed class UsageScope:IDisposable {
        public readonly Pilot Owner;
        public string Id=Guid.NewGuid().ToString("N");
        public string Chat="",Project="";
        readonly UsageScope? previous=usageScope.Value;
        public UsageScope(Pilot ui){Owner=ui;usageScope.Value=this;Bind();}
        public void Bind(){Chat=Owner.ChatKey;Project=Owner.book?.Id??"";}
        public void Dispose(){usageScope.Value=previous;}
    }
    static string FreshChat()=>DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss-fff")+"-"+Guid.NewGuid().ToString("N")[..8]+".json";
    string unsavedChat=FreshChat();
    string ChatKey=>current==null?unsavedChat:Path.GetFileName(current);
    string UsageFolder=>Path.Combine(root,"TokenUsage");
    readonly List<Usage> usageLog=[];
    readonly object usageGate=new();
    readonly Button usageButton=new(){Dock=DockStyle.Bottom,Height=29,Cursor=Cursors.Hand,FlatStyle=FlatStyle.Flat,
        BackColor=Color.White,ForeColor=Color.FromArgb(78,77,145),Font=F(13,true),AutoEllipsis=true,Text="Токени  ·  Статистика"};
    string usageError="";
    Action? refreshStats;
    Usage[] UsageRows(){lock(usageGate)return usageLog.ToArray();}
    void InitUsage(){
        usageButton.FlatAppearance.BorderSize=0;usageButton.FlatAppearance.MouseOverBackColor=Color.FromArgb(244,242,255);
        usageButton.Click+=(_,_)=>ShowUsage();
        usageButton.SizeChanged+=(_,_)=>DrawUsage();
        try{
            if(Directory.Exists(UsageFolder))
                foreach(string file in Directory.GetFiles(UsageFolder,"*.jsonl").OrderBy(s=>s))
                    foreach(var line in File.ReadLines(file)){
                        if(string.IsNullOrWhiteSpace(line))continue;
                        try{
                            var r=JsonSerializer.Deserialize<Usage>(line);
                            if(r!=null&&r.At!=default&&r.Chat!=null&&r.Project!=null&&r.TaskId!=null&&r.Model!=null&&r.Input>=0&&r.Output>=0)usageLog.Add(r);
                        }catch(JsonException){usageError="Пропуснат е повреден запис.";}
                    }
        }catch(Exception e){usageError="Грешка при четене • "+e.Message;}
        DrawUsage();
        var lastDay=DateTime.Today;
        var dayTimer=new System.Windows.Forms.Timer{Interval=30000};
        dayTimer.Tick+=(_,_)=>{if(lastDay!=DateTime.Today){lastDay=DateTime.Today;DrawUsage();refreshStats?.Invoke();}};
        dayTimer.Start();Disposed+=(_,_)=>dayTimer.Dispose();
    }
    static async Task CountUsage(string name,JsonNode response,bool localCapacity=true){
        var scope=usageScope.Value;
        if(scope==null||response["done"]?.GetValue<bool>()!=true)return;
        static long Number(JsonNode? n)=>long.TryParse(n?.ToString(),out var v)&&v>=0?v:0;
        string modelName=response["model"]?.ToString()??name;
        long inputCount=Number(response["prompt_eval_count"]),generated=Number(response["eval_count"]);
        if(response["prompt_eval_count"]==null&&response["eval_count"]==null)return;
        var at=DateTimeOffset.Now;
        int capacity=0;
        if(localCapacity)try{
            using var timeout=new CancellationTokenSource(650);
            var ps=await api.GetFromJsonAsync<JsonObject>("api/ps",timeout.Token).ConfigureAwait(false);
            scope.Owner.resident=Capacity.Decode(ps);
            scope.Owner.capacity=scope.Owner.capacity with{Running=scope.Owner.resident};
            var loaded=ps?["models"]?.AsArray().FirstOrDefault(m=>m?["name"]?.ToString()==modelName||m?["model"]?.ToString()==name);
            capacity=(int)Number(loaded?["context_length"]);
        }catch(Exception){/* Optional metadata. Keep actual counts even when the model unloads. */}
        scope.Owner.StoreUsage(new(at,scope.Id,scope.Chat,scope.Project,modelName,inputCount,generated,Number(response["eval_duration"]),capacity));
    }
    void StoreUsage(Usage row){
        lock(usageGate){
            usageLog.Add(row);
            try{
                Directory.CreateDirectory(UsageFolder);
                var file=Path.Combine(UsageFolder,row.At.UtcDateTime.ToString("yyyy-MM")+".jsonl");
                File.AppendAllText(file,JsonSerializer.Serialize(row)+"\n");
            }catch(Exception e){usageError="Статистиката не е записана • "+e.Message;}
        }
        if(IsDisposed||!IsHandleCreated)return;
        try{BeginInvoke((Action)(()=>{if(!IsDisposed){DrawUsage();refreshStats?.Invoke();}}));}
        catch(InvalidOperationException){}
    }
    static string Rate(IEnumerable<Usage> data){
        var valid=data.Where(r=>r.Nanoseconds>0).ToArray();
        double duration=valid.Sum(r=>(double)r.Nanoseconds);
        return duration==0?"—":(valid.Sum(r=>r.Output)*1e9/duration).ToString("N1");
    }
    void DrawUsage(){
        if(IsDisposed||usageButton.IsDisposed)return;
        var all=UsageRows();string key=ChatKey;
        var chatRows=all.Where(r=>r.Chat==key).ToArray();
        var last=chatRows.LastOrDefault();
        DrawContext(last);
        var task=chatRows.Where(r=>r.TaskId==last?.TaskId).ToArray();
        long today=all.Where(r=>r.Day==DateTime.Today).Sum(r=>r.Total);
        var percent=last is {Capacity:>0}?100d*last.Total/last.Capacity:0;
        var context=last is {Capacity:>0}?(percent>=85?"   ·   ⚠ ":"   ·   ")+"контекст "+(percent is >0 and <1?"<1%":$"≈ {percent:N0}%"):"";
        usageButton.ForeColor=usageError!=""||percent>=85?Color.Firebrick:Color.FromArgb(78,77,145);
        string shortText=$"Токени   ·   чат {chatRows.Sum(r=>r.Total):N0}   ·   днес {today:N0}";
        string full=$"Токени   ·   последна задача {task.Sum(r=>r.Total):N0}   ·   чат {chatRows.Sum(r=>r.Total):N0}   ·   днес {today:N0}"+context;
        usageButton.Text=(usageError!=""?"⚠  ":"")+(TextRenderer.MeasureText(full,usageButton.Font).Width+20<usageButton.Width?full:shortText)+"   ›";
        tips.SetToolTip(usageButton,(usageError==""?"":usageError+"\n")+
            (last==null?"":$"Последна заявка • {last.Model} · {last.Input:N0} входящи + {last.Output:N0} изходящи · {Rate([last])} токена/сек.\n"+
            (last.Capacity>0?$"Оценка за последния контекст • {last.Total:N0} / {last.Capacity:N0}\n":""))+
            $"Последна задача • {task.Length} заявки · вход {task.Sum(r=>r.Input):N0} · изход {task.Sum(r=>r.Output):N0}\nОтвори статистиката по модели, проекти и периоди");
    }
}
