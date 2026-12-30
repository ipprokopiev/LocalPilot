using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

partial class Pilot {
    // All fields originate here. Never forward a prompt, model response, path, exception message or compiler output.
    sealed partial class Diagnostics : IDisposable {
        internal static string Folder=>Path.Combine(root,"Logs");
        internal const int Limit=512*1024;
        const int Keep=8;
        static Diagnostics? current;
        readonly string session=Guid.NewGuid().ToString("N")[..12];
        readonly BlockingCollection<string> queue=new(1024);
        readonly System.Windows.Forms.Timer pulse=new(){Interval=1000};
        readonly Thread writer;
        long lastUI=Environment.TickCount64, lastReport;
        bool frozen;
        int counter,sequence,dropped;
        readonly ConcurrentDictionary<int,Call> calls=new();
        static readonly AsyncLocal<int> taskId=new();
        string file="";
        long length;
        static long Now=>Environment.TickCount64;
        static string Stamp()=>DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ",System.Globalization.CultureInfo.InvariantCulture);
        internal static FileInfo[] Files(){
            if(!Directory.Exists(Folder))return [];
            if(Linked(Folder))throw new IOException("Недостъпна папка за диагностика.");
            return new DirectoryInfo(Folder).EnumerateFiles("pilot-*.log")
                .Where(f=>Regex.IsMatch(f.Name,@"^pilot-[a-f0-9]{12}-[0-9]+\.log$")&&!Linked(f.FullName))
                .OrderByDescending(f=>f.LastWriteTimeUtc).ToArray();
        }
        internal Diagnostics(){
            current=this;
            writer=new Thread(WriteLoop){IsBackground=true,Name="LocalPilot diagnostics"};
            lastUI=Now;
            pulse.Tick+=(_,_)=>Interlocked.Exchange(ref lastUI,Now);
            pulse.Start();
            AppDomain.CurrentDomain.UnhandledException+=Crash;
            TaskScheduler.UnobservedTaskException+=Unobserved;
            LanReports.Start();writer.Start();
            Event("startup");Ram();
        }
        static void Crash(object sender,UnhandledExceptionEventArgs args){
            if(args.ExceptionObject is Exception e)Error("crash",e);
            current?.StopWriter();
        }
        static void Unobserved(object? sender,UnobservedTaskExceptionEventArgs args)=>Error("unobserved",args.Exception);
        static void Event(string value){
            var log=current;
            if(log==null)return;
            try{
                if(!log.queue.TryAdd($"{Stamp()} task={taskId.Value} {value}"))Interlocked.Increment(ref log.dropped);
            }catch(InvalidOperationException){}
        }
        internal static void Error(string area,Exception e){
            try{
                var inner=e.GetBaseException();
                var status=inner is HttpRequestException http?(int?)http.StatusCode:null;
                var frames=new StackTrace(inner,false).GetFrames()
                    .Select(x=>x.GetMethod()).Where(m=>m?.DeclaringType?.Assembly==typeof(Pilot).Assembly)
                    .Take(5).Select(m=>m!.DeclaringType!.Name+"."+m.Name);
                Event($"{area} type={inner.GetType().Name} hr={inner.HResult:X8} http={status} stack={string.Join(">",frames)}");
            }catch{}
        }
        internal static void Begin(Job job){
            if(current==null)return;
            taskId.Value=Interlocked.Increment(ref current.counter);
            Event("task.start job="+job);
        }
        internal static void End(long ms)=>Event("task.end elapsedMs="+ms);
        internal static void Cancel(bool requested)=>Event(requested?"task.cancelled":"task.timeout");
        internal static void Phase(string id,string state){
            if(state is not ("todo" or "active" or "ok" or "fail" or "skip" or "stop" or "unknown"))return;
            if(id.StartsWith("web",StringComparison.Ordinal))id="web";
            if(id is "plan" or "read" or "code" or "sdk" or "build" or "audit" or "modules" or "repair" or "visual" or "test" or "review" or "save")
                Event("phase="+id+" state="+state);
            else if(id=="web")Event("phase=web state="+state);
        }
        internal static void Loop(int cut,bool handoff)=>Event($"generation.cut position={cut} handoff={handoff}");
        internal static void ModelCancelled()=>Event("model.cancelled");
        internal static void StopRequested()=>Event("task.stopRequested");
        internal static void Wait(bool open)=>Event(open?"dialog.open":"dialog.closed");
        internal static void Repeat(int count)=>Event("repair.duplicate count="+count);
        internal static void Repair(int tried,int rejected,int level,bool switched=false)=>
            Event($"repair checked={tried} rejected={rejected} context={level} switched={switched}");
        internal static void Build(int exit,string output){
            if(exit!=0)CompilerLocations(output);
            string codes=string.Join(",",Regex.Matches(output,@"\b(?:CS|LP|NETSDK|MSB|NU)\d{3,5}\b")
                .Select(m=>m.Value).Distinct().Take(8));
            Event($"build.end exit={exit} diagnostics={codes}");
        }
        internal static void Building()=>Event("build.start");
        internal static void Review(int confirmed,int count,bool complete)=>Event($"audit confirmed={confirmed} total={count} complete={complete}");
        internal static Call? Request(string model,bool streaming,bool structured)=>current==null?null:new Call(current,model,streaming,structured);
        internal sealed class Call : IDisposable {
            readonly Diagnostics log;
            readonly int id,task;
            readonly long started=Now;
            long last=Now,next;
            int chars;
            bool finished;
            internal Call(Diagnostics owner,string name,bool streaming,bool structured){
                log=owner;task=taskId.Value;
                id=Interlocked.Increment(ref log.counter);
                var family=Regex.Match(name,@"^(?:qwen|llama|gemma|mistral|deepseek|phi|gpt-oss|codellama)(?:\d+(?:\.\d+)?)?(?:-coder)?(?=:|$)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant).Value;
                var size=Regex.Match(name,@":\d{1,3}(?:\.\d+)?[bB]$").Value;
                Event($"model.start call={id} family={(family==""?"other":family+size)} stream={streaming} structured={structured}");
                next=started+15000;
                log.calls[id]=this;
            }
            internal void Part(int count){
                if(count==0)return;
                Interlocked.Add(ref chars,count);
                Interlocked.Exchange(ref last,Now);
            }
            internal void Tick(long now){
                if(now<next)return;
                next=now+15000;
                long idle=now-Interlocked.Read(ref last);
                Event($"model.{(idle>=45000?"waiting":"progress")} owner={task} call={id} elapsedMs={now-started} noTextMs={idle} chars={Volatile.Read(ref chars)}");
            }
            internal void Complete()=>finished=true;
            public void Dispose(){
                log.calls.TryRemove(id,out _);
                Event($"model.end call={id} elapsedMs={Now-started} chars={chars} complete={finished}");
            }
        }
        internal void Check(long now){
            long delay=now-Interlocked.Read(ref lastUI);
            if(delay>=15000){
                if(!frozen||now-lastReport>=30000){
                    Event($"ui.unresponsive delayMs={delay} memoryMB={Environment.WorkingSet/1048576}");
                    frozen=true;lastReport=now;
                }
            }else if(frozen){Event("ui.recovered");frozen=false;}
            foreach(var call in calls.Values)call.Tick(now);
        }
        void Append(string line){
            if(file==""||length>=Limit){
                Directory.CreateDirectory(Folder);
                var existing=Files();
                foreach(var old in existing.Skip(Keep-1).Union(existing.Where(f=>f.LastWriteTimeUtc<DateTime.UtcNow.AddDays(-7)))){
                    try{old.Delete();}catch(IOException){}catch(UnauthorizedAccessException){}
                }
                string next=Path.Combine(Folder,$"pilot-{session}-{++sequence}.log");
                using(var fs=new FileStream(next,FileMode.CreateNew,FileAccess.Write,FileShare.Read)){
                    var header=Encoding.UTF8.GetBytes($"{Stamp()} LocalPilot {InstalledVersion.ToString(3)} session={session} Windows={Environment.OSVersion.Version} runtime={Environment.Version} CPU={Environment.ProcessorCount}\r\n");
                    fs.Write(header);length=header.Length;
                }
                file=next;
            }
            if(Linked(file)||Linked(Folder))throw new IOException();
            File.AppendAllText(file,line+"\r\n");
            LanReports.Observe(line);
            length+=Encoding.UTF8.GetByteCount(line)+2;
        }
        void WriteLoop(){
            while(!queue.IsCompleted){
                try{
                    if(queue.TryTake(out string? line,1000))Append(line);
                    int lost=Interlocked.Exchange(ref dropped,0);
                    if(lost>0)Append($"{Stamp()} dropped={lost}");
                    if(!queue.IsAddingCompleted)Check(Now);
                }catch(Exception){file="";if(queue.IsAddingCompleted)break;Thread.Sleep(1000);}
            }
        }
        void StopWriter(){
            queue.CompleteAdding();
            if(Thread.CurrentThread!=writer)writer.Join(1500);
        }
        public void Dispose(){
            LanReports.Stop();pulse.Dispose();
            AppDomain.CurrentDomain.UnhandledException-=Crash;
            TaskScheduler.UnobservedTaskException-=Unobserved;
            Event("shutdown");current=null;
            StopWriter();
        }
    }
}
