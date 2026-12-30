using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

partial class Pilot {
    sealed record PoolOptions(bool Sensors=false,bool Warm=false,bool AutoTest=false,bool AutoExam=false);
    sealed record Sample(string Key,string Kind,long Ms,long Tokens,bool Ok,DateTimeOffset At);
    sealed record BatchStat(int Parts,int Hosts,long Wall,long Work,int Transfers);
    static string PoolFile=>Path.Combine(root,"pool-options.json");
    static string SampleFile=>Path.Combine(root,"pool-samples.json");
    static string BatchFile=>Path.Combine(root,"pool-batches.json");
    static PoolOptions PoolPrefs(){
        try{return JsonSerializer.Deserialize<PoolOptions>(File.ReadAllText(PoolFile))??new();}catch{return new();}
    }
    static List<T> PoolRead<T>(string file) where T:class{
        try{return LocalStore.ReadList<T>(file,_=>true);}catch{return [];}
    }
    static readonly object poolLock=new();
    static void PushStat<T>(string path,T entry) where T:class{
        try{lock(poolLock){
            Directory.CreateDirectory(root);
            var items=PoolRead<T>(path);items.Add(entry);LocalStore.Write(path,items.TakeLast(800).ToList());
        }}catch(Exception ex){Diagnostics.Error("team.stats",ex);}
    }
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string,string> poolBusy=new();
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string,SemaphoreSlim> poolSlots=new();
    static string HostKey(TeamNode node)=>node.Address+"|"+node.Model;
    static async Task<string> TeamRequest(TeamNode server,string instruction,string data,CancellationToken ct,
        JsonNode? format=null,Action<string>? codeStream=null,string? kind=null){
        string key=HostKey(server);
        kind??=codeStream!=null?"Код":format?["properties"]?["edits"]!=null?"Редакция":format!=null?"Проверка":"Анализ";
        var slot=poolSlots.GetOrAdd(server.Address,_=>new SemaphoreSlim(1));
        await slot.WaitAsync(ct);
        long tokens=0;
        var clock=Stopwatch.StartNew();
        poolBusy[key]=kind;
        bool ok=false;
        try{
            var answer=await PoolCall(server,instruction,data,ct,format,codeStream,item=>{
                if(long.TryParse(item["eval_count"]?.ToString(),out var count))tokens=Math.Clamp(count,0,1000000);
            });
            ok=kind!="Тест"||answer.Trim().TrimEnd('.')=="42";
            return answer;
        }finally{
            poolBusy.TryRemove(key,out _);slot.Release();
            if(!ct.IsCancellationRequested)PushStat(SampleFile,new Sample(key,kind,Math.Max(1,clock.ElapsedMilliseconds),tokens,ok,DateTimeOffset.UtcNow));
        }
    }
    static double Speed(IEnumerable<Sample> samples){
        var valid=samples.Where(x=>x.Ok&&x.Ms>0&&x.Tokens>0).TakeLast(20).ToArray();
        return valid.Length==0?0:valid.Sum(x=>(double)x.Tokens)*1000/valid.Sum(x=>(double)x.Ms);
    }
    static double NodeScore(Sample[] stats,LoadInfo? load){
        var recent=stats.TakeLast(20).ToArray();
        var speed=Speed(recent);
        if(recent.LastOrDefault(x=>x.Kind=="Тест") is {Ok:false})speed=(speed>0?speed:1)*.25;
        double value=(speed>0?speed:1)*(1+recent.Count(x=>x.Ok))/(1+recent.Length);
        if(load!=null){
            if(load.Tight)value*=.2;
            if(load.Cpu>=90||load.Primary?.Busy>=90)value*=.4;
        }
        return value;
    }
    TeamNode[] Ranked(TeamNode[] nodes,int count,bool preferSpeed=true){
        var samples=PoolRead<Sample>(SampleFile);
        var ranked=nodes.Select(n=>{
            var stats=samples.Where(x=>x.Key==HostKey(n)&&DateTimeOffset.UtcNow-x.At<TimeSpan.FromDays(7)).TakeLast(20).ToArray();
            return (node:n,score:NodeScore(stats,PoolLoad(n)),known:stats.Count(s=>s.Ok&&s.Tokens>0)>=3);
        }).OrderByDescending(x=>x.score).ToArray();
        if(preferSpeed&&count>1&&ranked.Length>1&&ranked.All(x=>x.known))
            ranked=ranked.Where(x=>x.score*count>=ranked[0].score).ToArray();
        return ranked.Select(x=>x.node).ToArray();
    }

    bool benchRunning;
    long nextBench;
    async Task AutoBenchmark(){
        if(benchRunning||active!=null||Observing||Environment.TickCount64<nextBench)return;
        nextBench=Environment.TickCount64+300000;
        var options=PoolPrefs();
        if(!options.AutoTest&&!options.AutoExam)return;
        benchRunning=true;
        try{
            var samples=PoolRead<Sample>(SampleFile);
            var pending=ReadNodes().Where(n=>options.AutoTest&&n.Enabled&&!samples.Any(s=>s.Key==HostKey(n)&&s.Kind=="Тест"&&DateTimeOffset.UtcNow-s.At<TimeSpan.FromDays(1))).ToArray();
            using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(2));
            void Cancel(object? sender,FormClosedEventArgs args)=>timeout.Cancel();
            FormClosed+=Cancel;
            try{
                await Task.WhenAll(pending.Select(n=>ProbeSpeed(n,timeout.Token)));
                if(options.AutoExam&&active==null&&!Observing&&!capacity.Pressure){
                    timeout.CancelAfter(TimeSpan.FromMinutes(6));
                    var todo=ReadNodes().Where(n=>n.Enabled&&!samples.Any(s=>s.Key==HostKey(n)&&s.Kind=="Практически изпит"&&DateTimeOffset.UtcNow-s.At<TimeSpan.FromDays(7))).ToArray();
                    if(todo.Length>0){
                        await RefreshPool(todo,timeout.Token);
                        await Task.WhenAll(todo.Select(n=>RunExam(n,timeout.Token)));
                    }
                }
            }
            finally{FormClosed-=Cancel;}
        }catch(Exception e){Diagnostics.Error("team.benchmark",e);}
        finally{benchRunning=false;}
    }
    async Task<TeamNode[]> ReadyPool(TeamNode[] nodes,CancellationToken ct){
        var ready=await Task.WhenAll(nodes.Select(async n=>{
            try{await ValidateWorker(n,ct);return n;}
            catch(Exception e)when(!ct.IsCancellationRequested){Diagnostics.Error("team.probe",e);return null;}
        }));
        await RefreshPool(nodes,ct);
        return Ranked(ready.OfType<TeamNode>().ToArray(),nodes.Length,false);
    }
    Task WarmOthers(TeamNode[] nodes,TeamNode main,CancellationToken ct)=>
        PoolPrefs().Warm?Task.WhenAll(nodes.Where(n=>n!=main).Select(n=>WarmNode(n,ct))):Task.CompletedTask;
    async Task WarmNode(TeamNode n,CancellationToken ct){
        var load=PoolLoad(n);
        if(load==null||load.Total<=0||load.Tight||load.Cpu>=85||load.Primary?.Busy>=85)return;
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(45));
        try{
            using var http=TeamHttp(n.Address);
            var tags=await http.GetFromJsonAsync<JsonObject>("api/tags",limit.Token);
            var model=tags?["models"]?.AsArray().FirstOrDefault(m=>m?["name"]?.ToString()==n.Model);
            if(model==null||model["remote_model"]!=null||model["remote_host"]!=null||
                !long.TryParse(model["size"]?.ToString(),out var size)||size<=0||size*1.2+768*MiB>load.Budget)return;
            var ps=await http.GetFromJsonAsync<JsonObject>("api/ps",limit.Token);
            if(ps?["models"] is not JsonArray {Count:0})return;
            CheckModel(http,n.Model);
            using var response=await http.PostAsJsonAsync("api/generate",new{model=n.Model,stream=false,keep_alive="5m"},limit.Token);
            response.EnsureSuccessStatusCode();
        }catch(Exception e)when(!ct.IsCancellationRequested){Diagnostics.Error("team.warm",e);}
    }

    // One consumer per endpoint. Only incomplete parts are eligible for reassignment.
    async Task<T[]> PoolJobs<T>(TeamNode[] nodes,int[] weights,Func<int,TeamNode,bool,Task<T>> run,CancellationToken ct,
        bool adaptive=true) where T:class{
        if(nodes.Length==0||weights.Length==0)throw BadChange("Липсва работещ модел или задача.");
        var workers=Ranked(nodes,weights.Length,adaptive);
        if(!adaptive)workers=nodes;
        var order=Enumerable.Range(0,weights.Length).OrderByDescending(i=>weights[i]).ToArray();
        var answers=new T[weights.Length];
        var failed=new HashSet<TeamNode>();
        var attempts=new int[weights.Length];
        var used=new HashSet<string>();
        var clock=Stopwatch.StartNew();
        long work=0;
        Exception? last=null;
        while(answers.Any(x=>x==null)){
            ct.ThrowIfCancellationRequested();
            var pending=new System.Collections.Concurrent.ConcurrentQueue<int>(order.Where(i=>answers[i]==null));
            var available=workers.Where(n=>!failed.Contains(n)).ToArray();
            if(available.Length==0)available=nodes.Where(n=>!failed.Contains(n)).ToArray();
            if(available.Length==0)throw BadChange("Няма друг достъпен модел. "+last?.Message);
            async Task Drain(TeamNode n){
                await Task.Yield();
                while(pending.TryDequeue(out int i)){
                    ct.ThrowIfCancellationRequested();
                    var timer=Stopwatch.StartNew();
                    try{
                        answers[i]=await run(i,n,attempts[i]++>0);
                        lock(used){used.Add(n.Address);work+=timer.ElapsedMilliseconds;}
                    }catch(Exception e)when(!ct.IsCancellationRequested){
                        lock(failed){failed.Add(n);last=e;}return;
                    }
                }
            }
            await Task.WhenAll(available.Select(Drain));
        }
        ct.ThrowIfCancellationRequested();
        PushStat(BatchFile,new BatchStat(weights.Length,used.Count,clock.ElapsedMilliseconds,work,attempts.Sum()-weights.Length));
        return answers;
    }
}
