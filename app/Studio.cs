using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using System.Text;

partial class Pilot {
    static bool StudioGoal(string q)=>Regex.IsMatch(q,@"(?i)^/exe\s+/studio(?:\s|$)");
    sealed record UnitSpec(string name,string contract,string[] needs);
    sealed record Blueprint(string storage,UnitSpec[] units);
    sealed record Piece(string Code,string Author);
    sealed record Milestone(string Goal,Blueprint Plan,Dictionary<string,Piece> Files);
    sealed record Grade(string Key,string Role,bool Success,long Ms,DateTimeOffset At);
    static string StudioPath(string id,string task)=>Path.Combine(root,"studio-"+StudioHash(id+"\n"+task)+".json");
    static string Grades=>Path.Combine(root,"studio-scores.json");
    static string StudioHash(string text)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    static void GradeNode(TeamNode n,string role,bool ok,long ms)=>PushStat(Grades,new Grade(HostKey(n),role,ok,ms,DateTimeOffset.UtcNow));
    static TeamNode[] Specialists(IEnumerable<TeamNode> nodes,string role){
        var history=PoolRead<Grade>(Grades);
        return nodes.OrderByDescending(n=>{
            var h=history.Where(g=>g.Key==HostKey(n)&&(g.Role==role||((role=="Логика"||role=="Интерфейс")&&g.Role=="Обща проверка"))).TakeLast(20).ToArray();
            return (1d+h.Count(g=>g.Success))/(2+h.Length);
        }).ToArray();
    }
    const string DesignSchema="""
    {"type":"object","properties":{"storage":{"type":"string"},"units":{"type":"array","minItems":1,"maxItems":8,"items":{"type":"object","properties":{"name":{"type":"string","pattern":"^[A-Z][A-Za-z0-9_]{0,49}$"},"contract":{"type":"string"},"needs":{"type":"array","items":{"type":"string"}}},"required":["name","contract","needs"]}}},"required":["storage","units"]}
    """;
    static Blueprint WithEntry(Blueprint plan,string platform){
        var local=plan.units.Select(u=>u.name).ToHashSet();
        plan=plan with{units=plan.units.Select(u=>u with{needs=u.needs.Where(local.Contains).Distinct().ToArray()}).ToArray()};
        if(local.Contains("Program"))return plan;
        return plan with{units=[..plan.units,new UnitSpec("Program","static void Main() coordinates "+platform+" and connects all supporting classes.",plan.units.Select(x=>x.name).ToArray())]};
    }
    static List<UnitSpec[]> Layers(Blueprint plan){
        if(plan.units is not {Length:>=2 and <=8}||plan.units.Any(u=>u==null||!Regex.IsMatch(u.name??"","^[A-Z][A-Za-z0-9_]{0,49}$")||
            string.IsNullOrWhiteSpace(u.contract)||u.contract.Length>2000||u.needs==null)||
            plan.units.Select(u=>u.name).Distinct().Count()!=plan.units.Length||!plan.units.Any(u=>u.name=="Program"))throw BadChange("Липсва валиден план с Program.");
        var done=new HashSet<string>();
        var levels=new List<UnitSpec[]>();
        while(done.Count<plan.units.Length){
            var ready=plan.units.Where(u=>!done.Contains(u.name)&&u.needs.All(done.Contains)).ToArray();
            if(ready.Length==0)throw BadChange("Цикъл или неизвестна зависимост.");
            levels.Add(ready);foreach(var u in ready)done.Add(u.name);
        }
        return levels;
    }
    static string StudioApi(string src){
        var unit=SyntaxFactory.ParseCompilationUnit(src);
        return string.Join("\n",unit.Members.OfType<TypeDeclarationSyntax>().Select(t=>
            t.Modifiers+" "+t.Keyword+" "+t.Identifier+t.ParameterList?.ToString()+" "+t.BaseList+"\n"+
            string.Join("\n",t.Members.Where(m=>!m.Modifiers.Any(x=>x.IsKind(SyntaxKind.PrivateKeyword))).Select(m=>m switch{
                BaseMethodDeclarationSyntax f=>f.WithBody(null).WithExpressionBody(null).ToString(),
                PropertyDeclarationSyntax p=>p.Type+" "+p.Identifier+" "+string.Join(" ",p.AccessorList?.Accessors.Select(a=>a.Keyword.Text)??[]),
                _=>m.ToString().Split('=')[0]
            }))));
    }
    static string WithoutNamespace(string source){
        var unit=SyntaxFactory.ParseCompilationUnit(source);
        if(unit.ContainsDiagnostics||unit.Members is not [BaseNamespaceDeclarationSyntax ns]||ns.Externs.Count!=0)return source;
        return unit.AddUsings(ns.Usings.ToArray()).WithMembers(ns.Members).ToFullString();
    }
    // Some models answer with several assigned types in one stream. Keep each owner separate.
    static Dictionary<string,string> SeparateReply(string source,Blueprint plan,UnitSpec requested){
        var unit=SyntaxFactory.ParseCompilationUnit(WithoutNamespace(source));
        var names=plan.units.Select(u=>u.name).ToHashSet();
        var types=unit.Members.OfType<BaseTypeDeclarationSyntax>().ToArray();
        if(unit.ContainsDiagnostics||unit.Members.Count!=types.Length||!types.Any(t=>t.Identifier.ValueText==requested.name))
            throw BadChange("Return only class "+requested.name+" with valid C# syntax. "+unit.GetDiagnostics().FirstOrDefault());
        var result=new Dictionary<string,string>();
        foreach(var group in types.GroupBy(t=>names.Contains(t.Identifier.ValueText)?t.Identifier.ValueText:requested.name)){
            var part=unit.WithMembers(SyntaxFactory.List<MemberDeclarationSyntax>(group)).ToFullString();
            if(group.Key!=requested.name){
                try{CheckPiece(plan.units.Single(u=>u.name==group.Key),part,names);}
                catch(InvalidDataException){continue;}
            }
            result[group.Key]=part;
        }
        return result;
    }
    static void CheckPiece(UnitSpec spec,string src,IEnumerable<string>? reserved=null){
        var unit=SyntaxFactory.ParseCompilationUnit(src);
        var types=unit.Members.OfType<BaseTypeDeclarationSyntax>().ToArray();
        var names=types.Select(t=>t.Identifier.ValueText).ToArray();
        var main=unit.DescendantNodes().OfType<MethodDeclarationSyntax>().Where(x=>x.Identifier.ValueText=="Main").ToArray();
        if(unit.ContainsDiagnostics||unit.ContainsDirectives||unit.AttributeLists.Count>0||unit.Externs.Count>0||
            types.Length!=unit.Members.Count||types.Length>8||!names.Contains(spec.name)||names.Distinct().Count()!=names.Length||
            names.Any(n=>n!=spec.name&&(n=="Program"||reserved?.Contains(n)==true))||
            main.Length!=(spec.name=="Program"?1:0)||main.Any(x=>x.Parent is not TypeDeclarationSyntax t||t.Identifier.ValueText!="Program"))
            throw BadChange("Expected a top-level "+spec.name+" without namespace or duplicate types. Only Program defines Main. "+unit.GetDiagnostics().FirstOrDefault());
    }
    sealed partial class WorkPlan {
        string? checkpoint;
        public void StudioOutcome(bool ok,string src,string? dest=null){
            if(dataSpec!=null&&dest!=null)LocalStore.Write(Path.Combine(dest,"architecture.json"),dataSpec);
            if(studio==null)return;
            if(dest!=null){
                var files=AppSources(dest).Select(f=>(Path.GetFileName(f),File.ReadAllText(f)));
                LocalStore.Write(Path.Combine(dest,"architecture.json"),new{studio.Plan,Index=InspectSources(files,default)});
                if(checkpoint!=null&&File.Exists(checkpoint))File.Delete(checkpoint);
                return;
            }
            foreach(var author in studio.Files.Values.Select(p=>p.Author).Distinct())
                PushStat(Grades,new Grade(author,"Обща проверка",ok,0,DateTimeOffset.UtcNow));
            if(ok)Draft(src,studio.Goal);
        }
        Milestone? studio;
        public TeamNode? Examiner;
        public async Task<string> Studio(string task,Action<string> tell,Action<string>? stream,CancellationToken ct){
            var self=new TeamNode(api.BaseAddress!.AbsoluteUri,model);
            var fleet=ui.AutoPool();
            if(fleet.Length<2||!fleet.Any(n=>n.Address==self.Address)||!ui.AskUser(Notice.Access,"Да включа ли екипа?","Заданието, описанията на класовете и контролите за тестове могат да достигнат до всеки от показаните модели по HTTP. При отказ остава избраният модел.","Разпредели",string.Join("\n",fleet.Select(n=>n.Label())),task))fleet=[self];
            var online=await ui.ReadyPool(fleet,ct);
            if(online.Length>0)TeamModels=Specialists(TeamModels.Select(id=>self with{Model=id}),"Поправки").Select(x=>x.Model).ToArray();
            if(online.Length==0)throw BadChange("Няма достъпен модел за разработка.");
            string role=Terminal?"Логика":"Интерфейс";
            string platform=Terminal?"console stdin/stdout, handle EOF, no prompts":"Windows Forms with STAThread, Bulgarian controls and Application.Run";
            string goal=Regex.Replace(task,@"(?i)^/exe\s+/studio\s*","");
            if(goal.StartsWith("/data ",StringComparison.OrdinalIgnoreCase)&&!Terminal)return await DataActions(goal,self,tell,stream,ct);
            goal=WriterInput(goal);
            if(!Terminal&&DefaultAppearance(task))platform+=DesignBrief;
            if(UsesSqlite(task))platform+=DatabaseHint;
            checkpoint=StudioPath(ui.book?.Id??ui.ChatKey,task);
            if(ui.resuming&&File.Exists(checkpoint)){
                var saved=JsonSerializer.Deserialize<Milestone>(File.ReadAllText(checkpoint));
                if(saved?.Goal==task){
                    Layers(saved.Plan);
                    foreach(var (id,piece) in saved.Files)CheckPiece(saved.Plan.units.Single(u=>u.name==id),piece.Code,saved.Plan.units.Select(u=>u.name));
                    studio=saved;
                }
            }
            if(studio==null){
                var planners=Specialists(online,"Архитект");
                if(ui.InAuto)planners=planners.Concat(Writers.Select(id=>self with{Model=id})).DistinctBy(HostKey).ToArray();
                string feedback="";
                for(int attempt=0;attempt<3;attempt++){
                    var n=planners[attempt%planners.Length];
                    tell("Архитект · "+n.Label());
                    long tick=Environment.TickCount64;
                    try{
                        var raw=await TeamRequest(n,"Plan minimal .NET 10 C# "+platform+". Describe storage and schema if needed, otherwise none. Plan only supporting classes. Program.Main is assigned separately by the scheduler. Do not list Program as a dependency. Use one or two supporting classes with short public method signatures and explicit responsibilities for loading and saving. One per file. For each give name, compact contract (exact public C# signatures, static vs instance, responsibility) and needs (only names of other classes used from earlier steps, [] for independent). No namespaces, packages or code bodies. No cycles. Respect exact I/O.",goal+feedback,ct,JsonNode.Parse(DesignSchema),kind:"Архитект");
                        var plan=WithEntry(JsonSerializer.Deserialize<Blueprint>(raw)!,platform);
                        if(plan.units.Where(u=>u.name!="Program").All(u=>Regex.IsMatch(u.contract.Trim(),@"(?i)^(string|int|bool|double|decimal|number|text)$")))
                            throw BadChange("Plan actual classes with behavior and public methods. Fields and values are not modules.");
                        Layers(plan);studio=new(task,plan,new());GradeNode(n,"Архитект",true,Environment.TickCount64-tick);break;
                    }catch(Exception e)when(!ct.IsCancellationRequested){
                        GradeNode(n,"Архитект",false,Environment.TickCount64-tick);tell("Коригирам плана · "+Clip(e.Message));feedback="\nPrevious plan invalid: "+Clip(e.Message,200);if(attempt==2)throw;
                    }
                }
                LocalStore.Write(checkpoint,studio);
            }
            var board=studio!;
            if(ui.resuming&&ui.book?.Draft is {Length:>0} draft&&board.Files.Count==board.Plan.units.Length){
                ChooseAudit(online,board);Examiner=Specialists(online,"Тестер").OrderBy(n=>HostKey(n)==board.Files["Program"].Author).First();PairedCode=true;
                Mark("modules","ok","Възстановена чернова с план");
                return draft;
            }
            string contract=JsonSerializer.Serialize(board.Plan,new JsonSerializerOptions{Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping});
            Mark("modules","active","Архитектура · "+board.Plan.storage);
            foreach(var u in board.Plan.units)Mark("unit"+u.name,board.Files.ContainsKey(u.name)?"ok":"todo",u.name+".cs ← "+(u.needs.Length==0?"независим":string.Join(", ",u.needs)));
            foreach(var stage in Layers(board.Plan)){
                var batch=stage.Where(u=>!board.Files.ContainsKey(u.name)).ToArray();
                if(batch.Length==0)continue;
                string headers=string.Join("\n",board.Files.Values.Select(p=>StudioApi(p.Code)));
                async Task<Piece> Write(int i,TeamNode worker,bool retry){
                    var u=batch[i];string id="unit"+u.name;
                    string assignment=Terminal||u.name!="Program"&&!Regex.IsMatch(u.contract,@"(?i)\b(Form|Control|UI|Button)\b")?"Логика":role;
                    string label=u.name+".cs · "+worker.Label();
                    Mark(id,"active",label);tell("Пиша "+label);
                    int slot=ui.building&&!ui.IsDisposed&&ui.versions.Count>0?ui.versions.Count-1:-1;
                    if(slot>=0)ui.attempts.Items[slot]=label;
                    var progress=new FunctionProgress(checkpoint+"."+u.name+".partial");
                    string prefix=ui.resuming||retry?progress.Load():"";
                    if(prefix.Length>0){
                        if(slot>=0)ui.versions[slot].Append(prefix);
                        feeds[u.name]=label+"\r\n"+progress.Tail;
                    }
                    int chars=0;long nextUpdate=0;
                    void Receive(string s){
                        if(ui.IsDisposed||s.Length==0)return;
                        progress.Add(s);
                        if(slot<0||slot==ui.versions.Count-1)stream?.Invoke(s);
                        else{
                            ui.versions[slot].Append(s);ui.received+=s.Length;ui.lastChunk=ui.buildClock.Elapsed;
                            if(ui.monitorPane.Visible&&ui.attempts.SelectedIndex==slot&&ui.followCode.Checked)ui.codeFrame.Start();
                        }
                        chars+=s.Length;
                        if(Environment.TickCount64>=nextUpdate){
                            nextUpdate=Environment.TickCount64+1500;
                            feeds[u.name]=label+"\r\n"+progress.Tail;
                            Mark(id,"active",label+" · "+chars+" знака");
                        }
                    }
                    string reason="";
                    for(int round=0;;round++){
                        long start=Environment.TickCount64;
                        try{
                            if(prefix.Length>0)tell("Продължавам след запазена функция · "+label);
                            var src=await TeamRequest(worker,"Output only complete .NET 10 C# code for top-level type "+u.name+". No namespace, markdown, external packages, placeholders or other assigned types. Implement its full contract. Use standard usings. Only Program defines static Main. Respect already implemented signatures and exact input/output. Unless another format is requested use System.Text.Json for persistence. Handle startup load and save each mutation in the storage class itself. Avoid extra layers. Use compact methods. "+platform+". Keep concise."+(prefix.Length>0?" Return ONLY the remaining suffix after the saved method. Do not repeat the prefix. Close open scopes.":""),
                                goal+"\nPlan:\n"+contract+"\nAlready implemented declarations:\n"+headers+"\nYour type: "+u.name+" "+u.contract+reason+(prefix.Length>0?"\nSaved prefix:\n"+prefix:""),ct,codeStream:Receive,kind:assignment+" · "+u.name);
                            if(prefix.Length>0&&!src.TrimStart().StartsWith(prefix,StringComparison.Ordinal))src=prefix+"\n"+src;
                            var parts=SeparateReply(src,board.Plan,u);
                            src=parts[u.name];
                            CheckPiece(u,src,board.Plan.units.Select(x=>x.name).Concat(board.Files.Values.SelectMany(p=>SyntaxFactory.ParseCompilationUnit(p.Code).Members.OfType<BaseTypeDeclarationSyntax>().Select(t=>t.Identifier.ValueText))));
                            var piece=new Piece(src,HostKey(worker));
                            board.Files[u.name]=piece;
                            foreach(var extra in Layers(board.Plan).SelectMany(x=>x)){
                                if(batch.Contains(extra)||board.Files.ContainsKey(extra.name)||!parts.TryGetValue(extra.name,out var other)||
                                   !extra.needs.All(board.Files.ContainsKey))continue;
                                board.Files.Add(extra.name,new Piece(other,HostKey(worker)));
                                Mark("unit"+extra.name,"ok",extra.name+".cs · "+worker.Label()+" · отделен от общ отговор");
                            }
                            LocalStore.Write(checkpoint,board);
                            feeds[u.name]=label+"\r\n"+src;
                            progress.Reset();
                            GradeNode(worker,assignment,true,Environment.TickCount64-start);
                            Mark(id,"ok",label);return piece;
                        }catch(Exception e)when(!ct.IsCancellationRequested){
                            GradeNode(worker,assignment,false,Environment.TickCount64-start);
                            tell("Модул "+u.name+" · "+Clip(e.Message));if((e is HttpRequestException or IOException) && round==0){
                                for(int poll=0;poll<6;poll++){
                                    await Task.Delay(TimeSpan.FromSeconds(5),ct);
                                    try{await ValidateWorker(worker,ct);break;}catch(Exception)when(!ct.IsCancellationRequested){}
                                }
                            }
                            if(round>=1){Mark(id,"fail",label);throw;}
                            var alternatives=online.Concat(TeamModels.Select(id=>self with{Model=id})).DistinctBy(HostKey).ToArray();
                            if(ui.InAuto&&alternatives.Any(n=>HostKey(n)!=HostKey(worker))){
                                worker=Specialists(alternatives,assignment).First(n=>HostKey(n)!=HostKey(worker));
                                label=u.name+".cs · "+worker.Label();
                                tell("AUTO · смяна след неуспешен модул · "+label);
                                if(slot>=0)ui.attempts.Items[slot]=label;
                            }
                            prefix=e is IOException or HttpRequestException or OperationCanceledException || e.Message.Contains("Прекъснат") ? progress.Prefix : "";
                            if(prefix=="")progress.Reset();
                            chars=0;
                            if(slot>=0&&!ui.IsDisposed){ui.versions[slot].Clear().Append(prefix);if(ui.attempts.SelectedIndex==slot)ui.ShowAttempt();}
                            reason="\nFix previous error: "+Clip(e.Message,250);
                        }
                    }
                }
                var ranked=Specialists(online,batch.Any(u=>u.name=="Program"||Regex.IsMatch(u.contract,@"(?i)\b(Form|Control|UI|Button)\b"))?role:"Логика");
                await ui.PoolJobs(ranked,batch.Select(u=>u.contract.Length).ToArray(),Write,ct,false);
            }
            ChooseAudit(online,board);Examiner=Specialists(online,"Тестер").OrderBy(n=>HostKey(n)==board.Files["Program"].Author).First();
            Mark("examiner","active","Независими тестове · "+Examiner.Label());
            if(ui.building&&!ui.IsDisposed&&ui.versions.Count>0){
                ui.versions.Add(new());ui.attempts.Items.Add("Обединен код");ui.attempts.SelectedIndex=ui.versions.Count-1;
            }
            PairedCode=true;
            return JoinModules(board.Plan.units.Select(u=>board.Files[u.name].Code));
        }
    }
}
