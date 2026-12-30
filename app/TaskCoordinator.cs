using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

partial class Pilot
{
    async Task Run(string? search = null, string? sources = null)
    {
        string original = input.Text;
        watchStop?.Cancel();
        if(active==null&&!original.Trim().Equals("/memory",StringComparison.OrdinalIgnoreCase)&&!original.Trim().Equals("/памет",StringComparison.OrdinalIgnoreCase)){
            contextReport="";contextChat=ChatKey;DrawUsage();
        }
        var route = RequestRouter.Decide(original, active != null, search != null || resuming);
        switch (route.Target)
        {
            case EntryPoint.Stop: Diagnostics.StopRequested(); active?.Cancel(); return;
            case EntryPoint.Core: await RunCore(search, sources); return;
            case EntryPoint.Knowledge:
            case EntryPoint.Lookup:
                if (route.Argument == "") { input.Clear(); ShowKnowledge(); return; }
                if (documents.Count != 0 || photo != null) { Inform("Премахни прикачените файлове, за да питаш само по базата знания."); return; }
                await RunDocuments(route.Argument, route.Target == EntryPoint.Lookup); return;
            case EntryPoint.Shelf: input.Clear();ShowShelf(route.Argument);return;
            case EntryPoint.Demo: input.Clear();await ShowDemos(route.Argument);return;
            case EntryPoint.Team: await RunTeam(route.Argument); return;
            case EntryPoint.Mcp: await RunMcp(route.Argument); return;
            case EntryPoint.Schedule: input.Clear(); ShowSchedules(this, route.Argument); return;
            case EntryPoint.Skills: input.Clear(); ShowSkills(this); return;
        }
        if(TeachTerm(original.Trim())||MemoryCommand(original))return;
        LocalSkill? skill; string task;
        try { (skill, task) = ResolveSkill(ReadSkills(), original); }
        catch (Exception ex)
        {
            if (original.TrimStart().StartsWith('$') || original.TrimStart().StartsWith("/skill ", StringComparison.OrdinalIgnoreCase)) { Inform(ex.Message, true); return; }
            Say("LocalPilot", "Не успях да заредя уменията. Продължавам без тях.");
            await RunCore(); return;
        }
        if (skill == null) { await RunCore(); return; }
        if (string.IsNullOrWhiteSpace(task)) { status.Text = "Добави задача след името на умението."; input.Focus(); return; }
        if (DesktopRequest(task) || IsWebRequest(task) || CartRequest(task) || PublishCommand(task) || IsUpdateCommand(task) ||
           (documents.Count == 0 && DocumentIntent(task) == null && Classify(task, false) == Job.PC))
        {
            if (original != task) { Inform("Уменията са за чат, код и документи. Изпрати системната команда отделно."); return; }
            await RunCore(); return;
        }
        var before = currentSkill.Value;
        try
        {
            input.Text = task; currentSkill.Value = skill;
            Say("LocalPilot", "Умение · " + skill.Name, step: true);
            await RunCore();
        }
        finally
        {
            currentSkill.Value = before;
            if (!IsDisposed && input.Text == task && original != task) input.Text = original;
        }
    }

    async Task RunCore(string? search = null, string? sources = null)
    {
        if (active != null) { Diagnostics.StopRequested(); active.Cancel(); return; }
        if(search==null&&!resuming&&System.Text.RegularExpressions.Regex.Match(input.Text.Trim(),@"(?is)^/canvas(?:\s+(.*))?$") is {Success:true} canvasCommand){
            input.Clear();OpenCanvas(instruction:canvasCommand.Groups[1].Value);return;
        }
        if(Observing && (resuming||search==null&&BlockedInObserve(input.Text))){Say("LocalPilot","Режим „Наблюдение“ • разрешени са въпроси и анализ. Смени режима от менюто на агента.");return;}
        if(search==null&&!resuming&&input.Text.Trim().Equals("/files",StringComparison.OrdinalIgnoreCase)){input.Clear();Say("LocalPilot",FileHelp);return;}
        if(search==null&&!resuming&&PrepareAgentInput())return;
        if(search==null&&!resuming&&UseComfy(input.Text.Trim())){await RunComfy(input.Text.Trim());return;}
        if (search == null && !resuming && PrepareScan()) return;
        if(search==null&&!resuming&&photo==null&&IsWorkflow(input.Text)){await RunDocuments();return;}
        if(search==null&&!resuming&&photo==null&&documents.Count==0&&RestoreEditTarget(input.Text))return;
        if (search == null && (documents.Count != 0 || !resuming && photo == null && DocumentIntent(input.Text) != null))
        {
            if (resuming) { Inform("Махни документите преди продължаване на задачата."); return; }
            await RunDocuments(); return;
        }
        if (search == null && input.Text.Trim() == "") return;
        if (search == null && !resuming && PublishCommand(input.Text)) { await PublishFromChat(); return; }
        if (search == null && !resuming && IsUpdateCommand(input.Text)) { await UpdateFromChat(); return; }
        if (search == null && !resuming && ShowRecap()) return;
        if (search == null && !resuming && photo == null && recentApp != null && ButtonQuestion(input.Text.Trim())) { AnswerButton(input.Text.Trim()); return; }
        if (search == null && !resuming && WantsResume(input.Text) && book?.Last?.Pending == true) { await ResumeEntry(); return; }
        var newScript = search == null && photo == null ? ScriptChoice(input.Text.Trim()) : null;
        bool desktop = search == null && DesktopRequest(input.Text);
        if (desktop && photo != null) { Inform("Премахни снимката преди управление на прозорец."); return; }
        bool testingProject = search == null && IsTest(input.Text);
        bool followApp = (recentApp != null || book != null && projectChosen) && photo == null && search == null && FollowUp(input.Text);
        bool editing = !desktop && newScript == null && search == null && (IsEdit(input.Text) || testingProject || followApp);
        if (editing)
        {
            if (photo != null) { Inform("Махни снимката преди редактиране на проект."); return; }
            if (recentApp == null && !projectChosen && !ChooseProject()) return;
            if (!followApp && !testingProject && input.Text.Trim().Length <= 5) { status.Text = "След /edit опиши желаната промяна."; return; }
        }
        bool localPc = desktop && NativeCommand(input.Text) != null;
        var job = localPc ? Job.PC : desktop ? Job.Vision : editing || resuming || newScript != null ? Job.Code : Classify(search ?? input.Text.Trim(), search != null);
        if(search==null&&!resuming&&!editing&&newScript==null&&UseParallelChat(input.Text.Trim(),job)){
            await RunTeam(input.Text.Trim(),true);return;
        }
        string? name = localPc ? "Windows" : Pick(job);
        if (name == null) { Inform(Unavailable(job)); return; }
        if (job == Job.Code && InAuto) name = ResolveAgent(AgentRole.Writer, name);
        name = SelectForLoad(name, job);
        assignedName = name; SyncPicker();
        CloseTests(); hiddenTests = false;
        using var taskUsage = new UsageScope(this);
        using var recovery = new RecoveryScope(InAuto ? RegularModels.ToArray() : [], job, msg =>
        {
            if (!IsDisposed) BeginInvoke((Action)(() => { if (!IsDisposed) { status.Text = msg; Journal(msg); } }));
        }, () => capacity).Activate();
        Diagnostics.Begin(job);
        var submittedPhoto = search == null ? photo : null; if (submittedPhoto != null) ClearAttachment(); if (monitorPane.Visible) ToggleView(false); var question = search ?? input.Text.Trim(); if (search == null) input.Clear(); Say(search == null ? "ТИ" : "ТЪРСЕНЕ В " + engine.Name.ToUpperInvariant(), question, search == null ? submittedPhoto : null); if (sources != null) Say("ИЗТОЧНИЦИ • ОТКЪСИ", sources);
        if(job==Job.Code||WantsExe(question)||editing||newScript!=null)StartTrace(question);
        if (decision != "") Say("LocalPilot", decision);
        active = new(); UpdateResume(); active.CancelAfter(TimeSpan.FromMinutes(WantsExe(question) ? 45 : 10)); var ct = active.Token;
        using var timer = new System.Windows.Forms.Timer { Interval = 500 }; var elapsed = Stopwatch.StartNew(); bool started = false;
        void Progress() { if (desktopStatus != null) { status.Text = desktopStatus + "   ·   Ctrl + Alt + F8 спира управлението"; return; } if (live != null && !driving && !building) { status.Text = "Планирам задачата…   " + (int)elapsed.Elapsed.TotalSeconds + " сек.   ·   " + name; return; } if (driving) { status.Text = webPhase + "   ·   " + (int)elapsed.Elapsed.TotalSeconds + " сек."; return; } if (building) { RefreshMonitor(); return; } status.Text = (started ? "Пиша отговора…" : "Подготвям отговор…") + "   " + (int)elapsed.Elapsed.TotalSeconds + " сек.   ·   " + name; }
        timer.Tick += (_, _) => Progress(); Progress(); timer.Start(); send.Text = "Стоп"; foreach (Control c in new Control[] { skillsKey, pilotWeb, web, strip, keysAttach, removePhoto, agent, model, folder, reset, reload }) c.Enabled = false;
        try
        {
            if(Observing&&(editing||desktop||newScript!=null||job==Job.Image||WantsExe(question)||CartRequest(question)||IsWebRequest(question)||!split.Panel2Collapsed&&ParseWeb(question)!=null)){Say("LocalPilot","Наблюдение • действието е блокирано.");return;}
            if (desktop) { await DriveDesktop(question, name, ct); return; }
            if (newScript != null) { await CreateScript(question, name, newScript, ct); return; }
            if (editing && resuming && book?.Draft is string draft)
            {
                if (!AskUser(Notice.Access, "Да продължа от запазения код?", "Ще компилирам черновата в нова папка. Преди изпълнение ще поискам разрешение.", "Компилирай", book.Title, draft)) return;
                StartEntry(question, false);
                live = new(this, name, question); await live.Begin(true, true, false, ct);
                live.Mark("read", "ok", "Възстановен проект"); live.Mark("code", "ok", "Възстановена чернова"); live.Mark("review", "ok"); live.Start("sdk"); StartMonitor(name);
                active?.CancelAfter(Timeout.InfiniteTimeSpan);
                var resultPath = await BuildProgram(book.BuildGoal, name, Directory.GetParent(book.Folder)!.FullName, ct,
                    msg => SetStage(msg, false), StreamPart, Journal, DisplayPatch,
                    code => AskUser(Notice.Access, "Да тествам ли програмата?", live.Terminal ? "Конзолната програма и поправките се стартират с твоите права. Ще проверя входа и изхода." : "EXE и поправките се стартират с твоите права. Запазвам снимки на прозореца. " + VisionNotice(), "Тествай", book.Title, code), VisualSession(live.Reviewer), draft, live, ChooseRepair);
                live.Finish("Готово"); BindApp(Path.GetDirectoryName(resultPath)!, book.Goal); EndMonitor("Готово"); ToggleView(false);
                var result = BuildSummary(resultPath);
                CompleteEntry(result); SaveReply(question, result, resultPath); BuiltProgram(resultPath); return;
            }
            if (editing)
            {
                StartEntry(question, false);
                var request = followApp ? question : question[5..].Trim();
                live = new(this, name, testingProject && recentApp != null && !string.IsNullOrWhiteSpace(originalGoal) ? originalGoal : request);
                await live.Begin(true, recentApp != null, testingProject && recentApp == null, ct);
                var resultText = await EditProject(ProjectPath, request, name, ct, testingProject, recentApp != null);
                if (IsDisposed) return;
                if (monitorPane.Visible) ToggleView(false);
                live.Finish(resultText.Contains("Отказано") || resultText.Contains("отказани") ? "Отказано" : "Незавършено"); EndMonitor("Край");
                CompleteEntry(resultText, live.Final?.Caption is "Незавършено" or "Грешка");
                var file = resultText.StartsWith("**Компилирах MyApp.exe**") && recentApp != null ? Path.Combine(recentApp, "MyApp.exe") : null;
                SaveReply(question, resultText, file);
                if (file != null) BuiltProgram(file);
                return;
            }
            if (job == Job.Image) { Say("LocalPilot", "Генерирам снимка • " + name); await MakeImage(question, name, ct); return; }
            if (search == null && submittedPhoto == null && (CartRequest(question) || IsWebRequest(question) || (!split.Panel2Collapsed && ParseWeb(question) != null && !WantsExe(question))))
            {
                await DriveWeb(question, name, ct); return;
            }
            if (search == null && submittedPhoto == null && WantsExe(question))
            {
                StartEntry(question, true);
                var seed = resuming ? book?.Draft : null;
                if(seed!=null&&StudioGoal(question)&&book!=null&&File.Exists(StudioPath(book.Id,question)))seed=null;
                live = new(this, name, question); await live.Begin(false, false, false, ct);
                if (seed != null) live.Mark("code", "ok", "Възстановена чернова");
                StartMonitor(name);
                active?.CancelAfter(Timeout.InfiniteTimeSpan);
                var path = await BuildProgram(question, name, DefaultFolder, ct, msg => { if (IsDisposed) return; SetStage(msg, msg.StartsWith("Пиша") || msg.StartsWith("Пренаписвам")); }, StreamPart, errors => { if (!IsDisposed) Journal(errors); }, DisplayPatch,
                code => AskUser(Notice.Access, "Да тествам ли програмата?", live.Terminal ? "Конзолната програма и поправките се стартират с твоите права. Ще проверя входа и изхода." : "EXE и поправките се стартират с твоите права. Запазвам снимки само на прозореца в проекта. " + VisionNotice(), "Тествай", live.Terminal ? "Конзола" : StageName(TestKind(question)), code), VisualSession(live.Reviewer), seed, live, ChooseRepair);
                live.Finish("Готово");
                BindApp(Path.GetDirectoryName(path)!, question); EndMonitor("Готово • MyApp.exe"); ToggleView(false);
                var reportFile = Path.Combine(Path.GetDirectoryName(path)!, "tests.txt");
                var reply = "**Компилирах " + Path.GetFileName(path) + "**\n" + path + "\n\nОпиши следващата промяна тук. Ще редактирам този проект.\n" + (File.Exists(reportFile) ? File.ReadLines(reportFile).Last(l => l.Contains("успешни проверки") || l.StartsWith("Без функционална проверка")) + "\nОтчет • " + reportFile : "Без изпълнение на тестове. Прегледай кода преди стартиране.") + VisualReport(path) + AuditSummary(path);
                CompleteEntry(reply); SaveReply(question, reply, path);
                BuiltProgram(path);
                return;
            }
            if (search == null && submittedPhoto == null)
            {
                bool weather = WeatherQuestion(question);
                if (weather || waitingCity)
                {
                    if (weather) { pendingDay = question.Contains("вдругиден", StringComparison.OrdinalIgnoreCase) ? 2 : question.Contains("утре", StringComparison.OrdinalIgnoreCase) ? 1 : 0; pendingWeather = question; }
                    var city = CityIn(question);
                    if (!weather && waitingCity && city == "" && System.Text.RegularExpressions.Regex.IsMatch(question, @"^[\p{L}.-]+(?: [\p{L}.-]+){0,2}$")) city = question;
                    if (!weather && city == "") { waitingCity = false; }
                    else
                    {
                        if (city == "") city = homeCity;
                        if (city == "") { waitingCity = true; Say("LocalPilot", "За кой град? Напиши само името, например „Варна“. Ще го използвам и след затваряне. Изпращам града към Open-Meteo."); return; }
                        waitingCity = false;
                        timer.Stop(); status.Text = "Проверявам прогнозата за " + city + "…";
                        var forecast = await Forecast(city, pendingDay, ct); homeCity = city; Remember(); Say("ВРЕМЕТО", forecast);
                        history.Add(new("user", pendingWeather + " • " + city)); history.Add(new("assistant", forecast)); Persist(); return;
                    }
                }
                if (System.Text.RegularExpressions.Regex.IsMatch(question, @"(?i)\b(новини|последни новини|актуална цена|актуални цени|потърси|търси в интернет|какво се случва днес)\b") && question.Length <= 300 && !question.Contains('\n') && AskUser(Notice.Search, "Да потърся ли в интернет?", "Към " + engine.Name + " ще бъде изпратен само следният текст.", "Търси с " + engine.Name, question))
                {
                    var found = await Search(question, ct, this); if (found.Count == 0) throw new Exception("Няма четими резултати от " + engine.Name + ". Опитай „Търси ↗“ → „В браузъра“.");
                    sources = string.Join("\n\n", found.Take(5).Select((h, i) => $"[{i + 1}] {h.Title}\n{h.Source}\n{h.Summary}")); Say("ИЗТОЧНИЦИ • " + engine.Name.ToUpperInvariant(), sources);
                }
            }
            if (sources != null) { job = Job.Web; name = SelectForLoad(Pick(Job.Web) ?? name, job); assignedName = name; SyncPicker(); }
            bool tools = !Observing && job == Job.PC && sources == null;
            bool enrich=sources==null&&!tools&&submittedPhoto==null;
            int capacityHint=UsageRows().LastOrDefault(r=>r.Model==name&&r.Capacity>0)?.Capacity??8192;
            int budget=Math.Clamp(capacityHint*2-3000-question.Length,1600,20000);
            var scope=enrich?ActiveScope:null;
            var prior=await Task.Run(()=>CompactHistory(history,question,budget,enrich&&contextOptions.Summarize,scope),ct);
            var recall=enrich?await RecallContext(question,name,prior.Summary,ct):new Recall("",[],false);
            string project=enrich&&book!=null?ProjectContext():"";
            var context=string.Join("\n",new[]{project,recall.Material}.Where(x=>x!=""));
            using var privateScope=recall.Private?new RecoveryScope([],job,_=>{}).Activate():null;
            var requestContext = new ConversationRequest(question, submittedPhoto, sources,
               context.Length==0?null:context,tools,prior.Recent);
            var conversation = new ConversationEngine((messages, actions, stream, token) => Ask(name, messages, actions, token, stream), Act);
            bool review=enrich&&!recall.Private&&currentSkill.Value==null&&ComplexRequest(question);
            var response = review?await ReviewedAnswer(requestContext,name,ct):await conversation.Respond(requestContext, chunk =>
            {
                if (chunk.Length == 0 || IsDisposed) return;
                if (!started) { Say(name, "", null, Duration(elapsed)); started = true; }
                Post(new { kind = "chunk", text = chunk }); log.AppendText(chunk);
            }, text => Say(name, text, null, Duration(elapsed)), result => Say("РЕЗУЛТАТ", result), ct);
            if(review)Say(name,response.Answer??"",null,Duration(elapsed));
            else if (!tools) { Post(new { kind = "end" }); log.AppendText("\n\n"); }
            if (response.Answer != null)
            {
                var resultText=response.Answer;
                if(recall.Hits.Count>0){
                    var sourcesNote=SourceList(recall.Hits,response.Answer);
                    resultText+=sourcesNote;Say("ИЗТОЧНИЦИ",sourcesNote.Trim());
                }
                var retain=recall.Private&&recall.Hits.Count==0?scope:null;
                history.Add(new("user",question,KnowledgeOnly:recall.Private,MemoryScope:retain));
                history.Add(new("assistant",resultText,KnowledgeOnly:recall.Private,MemoryScope:retain));Persist();
            }
            if (response.LimitReached) Say("ПАУЗА", "Достигнати са 10 стъпки.");
        }
        catch (OperationCanceledException) { Diagnostics.Cancel(ct.IsCancellationRequested); live?.Finish("Спряно"); CompleteEntry("Задачата е прекъсната.", true); EndMonitor("Спряно"); if (!IsDisposed) Say("СТОП", ct.IsCancellationRequested ? "Прекратено. Вече направените промени остават." : "Връзката отне твърде дълго. Опитай пак."); }
        catch (Exception e) { Diagnostics.Error("task.error", e); live?.Finish("Грешка"); CompleteEntry(e.Message, true); if (building && !IsDisposed) { Journal(e.Message); EndMonitor("Грешка при създаването"); } if (!IsDisposed) Say("ГРЕШКА", e.Message); }
        finally { Diagnostics.End(elapsed.ElapsedMilliseconds); live?.Finish("Незавършено"); CompleteEntry("Задачата е прекъсната.", true); live = null; timer.Stop(); active.Dispose(); active = null; UpdateResume(); assignedName = null; if (!IsDisposed) { RefreshThreads(); send.Text = "Изпрати ↑"; status.Text = photo == null ? TitleOf(job) + "  ·  " + name : "Прикачена снимка за следващия въпрос"; foreach (Control c in new Control[] { skillsKey, pilotWeb, web, strip, keysAttach, removePhoto, agent, model, folder, reset, reload }) c.Enabled = true; input.Focus(); } }
    }
}
