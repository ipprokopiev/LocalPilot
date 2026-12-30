using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

partial class Pilot
{
    static string dotnetExe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "dotnet.exe");
    const string install = "Инсталирай .NET 10 SDK за Windows x64 от https://dotnet.microsoft.com/download/dotnet/10.0 и рестартирай LocalPilot. За стартиране е нужен .NET 10 Desktop Runtime.";
    static async Task<(int code, string log)> Dot(string path, CancellationToken ct, params string[] args)
    {
        Diagnostics.Building();
        var info = new ProcessStartInfo(dotnetExe) { WorkingDirectory = path, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        info.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en-US";
        foreach (var a in args) info.ArgumentList.Add(a);
        using var p = Process.Start(info)!;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct); limit.CancelAfter(TimeSpan.FromMinutes(3));
        var stdout = p.StandardOutput.ReadToEndAsync(); var stderr = p.StandardError.ReadToEndAsync();
        try { await p.WaitForExitAsync(limit.Token); } catch { if (!p.HasExited) p.Kill(true); ct.ThrowIfCancellationRequested(); throw new Exception("Компилирането отне над 3 минути. Провери .NET SDK."); }
        var output = await stdout + await stderr; Diagnostics.Build(p.ExitCode, output); return (p.ExitCode, output);
    }
    const string SingleProject = """
<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><OutputType>WinExe</OutputType><TargetFramework>net10.0-windows</TargetFramework>
<ImplicitUsings>enable</ImplicitUsings><UseWindowsForms>true</UseWindowsForms>
<EnableSingleFileAnalyzer>false</EnableSingleFileAnalyzer><EnableTrimAnalyzer>false</EnableTrimAnalyzer>
<DebugType>none</DebugType><NuGetAudit>false</NuGetAudit></PropertyGroup></Project>
""";
    static bool WantsExe(string q) => System.Text.RegularExpressions.Regex.IsMatch(q, @"(?i)^/exe\b|^(?:направи|създай|напиши|изгради|искам|може|би ли|генерирай|разработи|компилирай|дай)(?s:.*?)(?:калкулатор|програм[ак]|приложение|\.?exe\b|игра\b|бележник|таймер|хронометър)") && !System.Text.RegularExpressions.Regex.IsMatch(q, @"(?i)^(?!/exe).*(?:само код|без exe|на python|в html|за android)");
    static async Task<string> BuildProgram(string question, string name, string project, CancellationToken ct, Action<string> tell, Action<string>? stream = null, Action<string>? diagnostic = null, Action<PatchView>? patch = null, Func<string, bool>? allowTest = null, TestSession? session = null, string? existingCode = null, WorkPlan? work = null, Func<int, int, string, RepairDecision>? decide = null)
    {
        if (!File.Exists(dotnetExe)) throw new Exception(install);
        var temp = Directory.CreateTempSubdirectory("LocalPilot-").FullName;
        var sdks = await Dot(temp, ct, "--list-sdks");
        if (!sdks.log.Split('\n').Any(x => x.StartsWith("10."))) throw new Exception(install);
        var runtimes = await Dot(temp, ct, "--list-runtimes");
        if (!runtimes.log.Contains("Microsoft.WindowsDesktop.App 10.")) throw new Exception(install);
        work?.Mark("sdk", "ok");
        const string app = "MyApp";
        File.WriteAllText(Path.Combine(temp, "global.json"), """{"sdk":{"version":"10.0.100","rollForward":"latestFeature"}}""");
        File.WriteAllText(Path.Combine(temp, "NuGet.Config"), "<configuration><packageSources><clear /></packageSources></configuration>");
        bool terminal = work?.Terminal ?? ConsoleGoal(question);
        var definition=terminal ? ConsoleProject : SingleProject;
        bool database=UsesSqlite(question)||UsesSqlite(existingCode??"");
        if(database){CopyDatabaseRuntime(temp);definition=DbProject(definition);}
        File.WriteAllText(Path.Combine(temp, app + ".csproj"), definition);
        string errors = "", code = "";
        async Task Generate(bool fallback)
        {
            work?.Start("code"); tell(fallback ? "Пренаписвам целия Program.cs по твой избор…" : "Пиша C# кода…");
            var prompt = "Write concise working C# for .NET 10 Windows Forms, one self-contained Program.cs. Only implement requested behavior. For simple tasks use one short [STAThread] static void Main() with local variables and direct event handlers. Use ApplicationConfiguration.Initialize() for startup. Construct controls in code. Add every visible control to its parent with form.Controls.Add(control) before Application.Run(form). No designer, partial classes, InitializeComponent, placeholders, third-party packages, scripts or shell commands. Bulgarian UI. Use loops for repeated controls. No timers, automatic changes, action limits or programmatic exit unless explicitly requested. Return only complete compilable C# source, no markdown.";
            if (work?.Complex == true) prompt = "Write complete .NET 10 WinForms C# with multiple independent top-level classes in one source stream. The host separates classes into files. Use all usings first. No namespace. Use a short Program class with [STAThread] Main, ApplicationConfiguration.Initialize() and Application.Run(new MainForm()). Keep the implementation small: normally just Program and MainForm : Form, one constructor per class. Add separate classes only for substantial domain logic. Avoid redundant layers, duplicated methods, unused code, comments, empty handlers and sample data. Use simple event lambdas or methods; every handler must be wired and fully implemented. Add each control to its parent with Controls.Add or Controls.AddRange. Use a layout panel or explicit non-overlapping positions with sufficient form ClientSize. Handle empty inputs, initial state and updates. Implement every original requirement fully. Bulgarian UI, no placeholders, scripts, markdown, external packages, designer, InitializeComponent or partial classes. Return only compilable source.";
            if (terminal) prompt = "Return complete C# .NET 10 console source for Program.cs only. No markdown, GUI, external packages or shell commands. Use stdin and stdout with UTF-8. Read only requested input, handle invalid data and EOF, produce exact requested output, no pauses or extra prompts. Finish after processing. Use Bulgarian for user messages.";
            else prompt += GenerationChecks(question);
            if(!terminal&&DefaultAppearance(question))prompt+=DesignBrief;
            if(database)prompt+=DatabaseHint;
            var messages = new List<object> { new { role = "system", content = prompt }, new { role = "user", content = work?.WriterInput(question)??question } };
            if (fallback) { messages.Add(new { role = "assistant", content = code }); messages.Add(new { role = "user", content = "Preserve the application and return the corrected full file. Compiler errors: " + errors }); }
            code = (!fallback && work != null ? await work.WritePair(question, tell, stream, ct) : null) ?? await GenerateWithHandoff(work?.Writers ?? [name], messages, question, temp, ct, tell, stream, work);
            if(!terminal&&work?.Data==null)code=DressWindow(code,question);
            work?.SyncGenerated(code);
        }
        if (existingCode == null) { await Generate(false); if (string.IsNullOrWhiteSpace(code)) throw new InvalidDataException("Празен код."); work?.Mark("code", "ok"); } else code = existingCode;
        int bestCount = int.MaxValue, bestSyntax = int.MaxValue, stalled = 0;
        Fault[] bestFaults = [];
        TestResult? bestTest = null;
        TestResult? conditionBaseline = null;
        var watch = new RetryWatch();
        var layoutWatch = new LayoutWatch();
        var layoutBackup = new VisualBackup(project);
        void Pause(string reason)
        {
            if (work == null) throw new InvalidOperationException(reason + " " + temp);
            if (!work.Retry(reason)) throw new OperationCanceledException(ct);
            ct.ThrowIfCancellationRequested();
        }
        var state = new RepairState(work?.TeamModels ?? [name]);
        string analysis = "", analyzed = "", analysisModel = "";
        int rejected = 0;
        bool pendingPatch = false;
        bool? testing = null; int bestStage = int.MaxValue;
        string bestLog = "", bestCode = code, bestErrors = "", feedback = "", compileMessage = "Компилирам " + app + ".exe…";
        var previous = new RepairBook(); previous.Add(code);
        int tries = previous.Checked, limit = previous.Limit;
        var references = new RepairDocs();
        var baseline = Modules(code, false);
        string author = "Roslyn";
        void Score(int stage, int count, bool rollback, string reason, Dictionary<string, string> files, string findings = "")
        {
            var delta = RepairBook.Delta(baseline, files);
            var message = $"Поправка {tries}/{limit} · {author} · " + RepairBook.Progress(bestStage, stage, bestCount, count) +
                $" · файлове {delta.files} · редове ≈{delta.lines} · " + reason;
            if(work?.Examiner!=null&&work.TeamModels.Contains(author))
                GradeNode(new TeamNode(api.BaseAddress!.AbsoluteUri,author),"Поправки",!rollback&&(count==0||count<bestCount),0);
            Diagnostics.Outcome(stage, count, rollback, delta.files, delta.lines);
            Record(message); work?.Mark("evaluation", "ok", message);
            if (count > 0 || rollback)
            {
                if (findings != "") Record(findings);
                previous.Failed(delta.example + " | " + findings + " | " + reason + " | " + Clip(errors, 140));
            }
            author = "Roslyn";
        }
        WorkPlan.Review? acceptedReview = null;
        string? acceptedSource = null;
        TestResult? acceptedTest = null;
        var gapAttempts = new Dictionary<int, int>();
        bool verifyingGap = false;
        bool preferModules = work?.PairedCode == true || work?.Complex == true || existingCode != null && Modules(existingCode, true).Count > 1;
        async Task<(int code, string log)> PublishSources(Dictionary<string, string> files)
        {
            foreach (var old in AppSources(temp)) File.Delete(old);
            foreach (var file in files) File.WriteAllText(Path.Combine(temp, file.Key), file.Value);
            return await Dot(temp, ct, "publish", app + ".csproj", "-c", "Release", "-r", "win-x64", "--self-contained", "false", "-p:PublishSingleFile=true", "-p:ImportDirectoryBuildTargets=false", "-p:ImportDirectoryBuildProps=false", "-o", "out");
        }
        var changes = Path.Combine(temp, "changes.txt");
        var learning = new Learning(question, info =>
        {
            Record(info);
            work?.Mark("experience", "ok", info);
        });
        void Record(string message)
        {
            File.AppendAllText(changes, message + Environment.NewLine);
            diagnostic?.Invoke(message);
        }
        while (true)
        {
            if(work?.Examiner==null) work?.Draft(verifyingGap?acceptedSource!:code, question);
            ct.ThrowIfCancellationRequested();
            work?.Start("build"); tell(compileMessage);
            var modules = Modules(code, preferModules);
            if (!pendingPatch && !verifyingGap) baseline = modules;
            var bracketInfo = BracketReport(ParseProgram(code));
            if (bracketInfo != "") Record(bracketInfo);
            if (modules.Count > 1) { work?.Mark("modules", "active", "Компилирам · " + string.Join(", ", modules.Keys)); Record("Модули • " + string.Join(", ", modules.Keys)); }
            var build = await PublishSources(modules);
            if (modules.Count > 1 && build.code != 0)
            {
                Record("Проверявам диагностиката и върху обединения код.");
                modules = new() { { "Program.cs", code } };
                build = await PublishSources(modules);
            }
            if (modules.Count > 1 || preferModules) work?.Mark("modules", modules.Count > 1 ? "ok" : "unknown", modules.Count > 1 ? "Файлове · " + string.Join(", ", modules.Keys) : "Кодът остана в един файл");
            File.WriteAllText(Path.Combine(temp, "build.log"), build.log);
            var exe = Path.Combine(temp, "out", app + ".exe");
            if (build.code == 0 && File.Exists(exe) && MissingParent(code) is string issue)
            {
                Record(issue);
                build = (1, build.log + "\n" + issue);
                File.WriteAllText(Path.Combine(temp, "build.log"), build.log);
            }
            if (build.code == 0 && File.Exists(exe) && UnattachedPanels(code) is { } detached)
            {
                string issueText = "Program.cs(" + detached.Lines.Split(',')[0] + ",1): error LP311: Panel with child controls is not attached to the form.";
                Record(issueText); build = (1, build.log + "\n" + issueText);
            }
            if (build.code == 0 && File.Exists(exe) && System.Text.RegularExpressions.Regex.IsMatch(question, @"(?i)избран|selected") && StaleSelection(code) is { } selection)
            {
                string issueText = "Program.cs(" + selection.Lines.Split(',')[0] + ",1): error LP312: Refresh the index from the current selection before removing a row.";
                Record(issueText); build = (1, build.log + "\n" + issueText);
            }
            TestResult? result = null;
            if (build.code == 0 && File.Exists(exe) && allowTest != null)
            {
                work?.Mark("build", "ok"); work?.Start("test"); testing ??= allowTest(code);
                if (testing == false) { if(work?.Examiner!=null)work.Mark("examiner","skip","Без изпълнение на тестовете"); work?.Mark("test", "skip", "Тестовете са пропуснати"); if (!terminal) work?.Mark("visual", "skip", "Без снимка и визуален тест"); }
                if (testing == true)
                {
                    session!.Examiner=work?.Examiner;
                    session.AutoChecks=work?.AutoChecks??[];
                    if (!terminal) session!.Visual?.Begin(); tell("Тествам · " + (terminal ? "конзолен вход и изход" : StageName(TestKind(question))) + "…");
                    try { result = terminal ? await session!.ConsoleTest(app, exe, null, question, Clip(code, 850), ct) : await Task.Run(() => WindowTests.Run(exe, question, ct, session!, app), ct); }
                    catch (NoCoverage e)
                    {
                        work?.Mark("test", "unknown", "Без функционална проверка"); Record(e.Message); File.AppendAllText(Path.Combine(temp, "tests.txt"), "Без функционална проверка • " + e.Message + "\n");
                        if (bestStage == 0 || verifyingGap && acceptedTest?.Passed == true)
                            result = new(false, "Липсва функционална проверка", "FAIL Missing coverage", "Missing previously passing test coverage", 1);
                    }
                    if(work?.Examiner!=null&&result==null)work.Mark("examiner","unknown","Без потвърден тест");
                    if (result?.Failure.StartsWith("Layout:") == true)
                    {
                        var saved = layoutBackup.Save(exe, code, result.Failure);
                        if (saved != null)
                        {
                            var notice = "Резервно копие • стартира, но не премина визуалната проверка. " + saved;
                            Record(notice); work?.BackupNotice(notice);
                        }
                    }
                    if (!terminal && session!.Visual != null) Record(await session.Visual.Review(temp, ct));
                    if (result != null)
                    {
                        if(result.Passed&&session!.Generated){
                            tell("Финално повторение на одобрените сценарии в чиста папка…");
                            var replay=Directory.CreateTempSubdirectory("LocalPilot-replay-");
                            try{
                                var copy=Path.Combine(replay.FullName,Path.GetFileName(exe));
                                File.Copy(exe,copy);
                                var repeated=terminal?await session.ConsoleTest(app,copy,null,question,Clip(code,850),ct):
                                    await Task.Run(()=>WindowTests.Run(copy,question,ct,session,app),ct);
                                result=repeated with{Log=result.Log+"\nПовторение на готовия EXE\n"+repeated.Log};
                            }catch(NoCoverage){
                                result=new(false,"Повторението не е потвърдено","FAIL replay","Missing previously passing test coverage",1);
                            }finally{try{replay.Delete(true);}catch(IOException){}catch(UnauthorizedAccessException){}}
                        }
                        if(work?.Examiner!=null)work.Mark("examiner",result.Passed?"ok":"fail",result.Summary);
                        Diagnostics.Test(result);
                        if (result.Failure.StartsWith("Layout:")) work?.Mark("test", "todo", "Функционални тестове след поправката"); else work?.Mark("test", result.Passed ? "ok" : "fail", result.Summary); Record(result.Summary);
                        File.AppendAllText(Path.Combine(temp, "tests.txt"), result.Summary + "\n" + result.Log + "\n");
                        if (!result.Passed)
                        {
                            var fail = RuntimeFaults(code, result)[0];
                            build = (1, build.log + "\nProgram.cs(" + fail.Line + ",1): error " + fail.Detail);
                            File.WriteAllText(Path.Combine(temp, "build.log"), build.log);
                        }
                    }
                }
            }
            ct.ThrowIfCancellationRequested();
            if (result?.Passed == true && RepairBook.Lost(verifyingGap ? acceptedTest : bestTest, result))
            {
                result = new(false, "Липсва предишна успешна проверка", result.Log, "Missing previously passing test coverage", 1);
                build = (1, build.log + "\nProgram.cs(1,1): error LP200: Missing previously passing test coverage");
            }
            if(!verifyingGap)work?.StudioOutcome(build.code==0&&File.Exists(exe),code);
            if(verifyingGap&&acceptedSource!=null)work?.Draft(acceptedSource,question);
            bool evaluated = previous.Verify(pendingPatch, build.code == 0 && File.Exists(exe), build.log);
            if (evaluated)
            {
                pendingPatch = false; watch.Applied();
                tries = previous.Checked; Diagnostics.Repair(tries, rejected, state.Level);
                Record($"Проверени поправки • {tries}/{limit} · отхвърлени предложения • {rejected}");
                work?.Mark("repair", "ok", $"Проверени поправки • {tries}/{limit}");
            }
            if (build.code == 0 && File.Exists(exe))
            {
                if (evaluated && !verifyingGap) learning.Record(code, true, result?.Passed == true);
                if (work != null)
                {
                    work.Mark("code", "ok");
                    var audit = acceptedSource == code ? acceptedReview! : await work.Audit(code, ct);
                    if (verifyingGap && (!audit.BetterThan(acceptedReview!) || acceptedTest?.Passed == true && result?.Passed != true))
                    {
                        Record("Няма потвърдено подобрение. Връщам последния работещ код.");
                        Score(0, 0, true, "Връщам кода · няма потвърдено подобрение", modules);
                        code = acceptedSource!; verifyingGap = false; work.SyncGenerated(code); work.Draft(code, question); continue;
                    }
                    if (evaluated) Score(result == null ? 3 : 0, 0, false, result?.Summary ?? "Компилирано без функционална проверка", modules);
                    if(result?.Passed==true)Record("Запазвам проверения код преди следващата промяна.");
                    baseline = modules;
                    work.Draft(code,question);
                    verifyingGap = false; acceptedReview = audit; acceptedSource = code; acceptedTest = result;
                    string report = work.Report(audit, modules);
                    File.WriteAllText(Path.Combine(temp, "requirements.txt"), report);
                    Record(report.Split('\n')[0]);
                    while (audit.Complete && tries < limit)
                    {
                        int missing = Enumerable.Range(0, audit.Evidence.Length).FirstOrDefault(i => audit.Evidence[i] == "" && gapAttempts.GetValueOrDefault(i) < 3, -1);
                        if (missing < 0) break;
                        int round = gapAttempts.GetValueOrDefault(missing);
                        gapAttempts[missing] = round + 1;
                        tell($"Допълвам изискване {missing + 1} · предложение {round + 1}/3…");
                        var extra = await work.FillGap(code, audit, missing, round, ct);
                        ct.ThrowIfCancellationRequested();
                        if (extra == null || SyntaxErrors(extra.Code) > 0 || !previous.Add(extra.Code))
                        {
                            rejected++; Diagnostics.Repair(tries, rejected, state.Level); Record("Неприложено предложение за изискване " + (missing + 1)); continue;
                        }
                        author = work.TeamModels[round % work.TeamModels.Length]; verifyingGap = true; pendingPatch = true; code = extra.Code; work.SyncGenerated(code);
                        patch?.Invoke(new(tries + 1, Diff: extra.Diff, Source: code)); Record(extra.Diff);
                        compileMessage = "Компилирам и проверявам допълнението…"; break;
                    }
                    if (verifyingGap) continue;
                    work.Report(audit, modules); work.Start("save");
                }
                ct.ThrowIfCancellationRequested();
                var dest = Directory.CreateDirectory(Path.Combine(project, app + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString()[..5])).FullName;
                foreach (var file in Directory.GetFiles(Path.Combine(temp, "out")))
                    if(!database||!System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(file),@"(?i)\.(?:db|sqlite3?)(?:-wal|-shm|-journal)?$"))
                        File.Copy(file, Path.Combine(dest, Path.GetFileName(file)));
                foreach (var file in modules.Keys.Concat(new[] { app + ".csproj", "build.log" })) File.Copy(Path.Combine(temp, file), Path.Combine(dest, file));
                foreach (var backup in Directory.GetFiles(temp, "Program.before-*.txt")) File.Copy(backup, Path.Combine(dest, Path.GetFileName(backup)));
                foreach (var png in Directory.GetFiles(temp, "window-*.png")) File.Copy(png, Path.Combine(dest, Path.GetFileName(png)));
                foreach (var file in new[] { "changes.txt", "Program.original.txt", "tests.txt", "visual.txt", "requirements.txt" }) if (File.Exists(Path.Combine(temp, file))) File.Copy(Path.Combine(temp, file), Path.Combine(dest, file));
                if(database)CopyDatabaseRuntime(dest);
                work?.StudioOutcome(true,code,dest);
                work?.Mark("save", "ok");
                tell("Подготвям документация и инсталатор…");
                try { await Package(dest, question, terminal, modules.Keys.ToArray(), result, work, ct); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
                {
                    work?.Mark("package", "fail", e.Message); diagnostic?.Invoke(e.Message);
                }
                return Path.Combine(dest, app + ".exe");
            }
            if (verifyingGap)
            {
                Record("Допълнението не премина проверките. " + Clip(build.log, 800));
                Score(RepairBook.Stage(result, SyntaxErrors(code)), result?.FailCount ?? ReadFaults(build.log).Length, true, "Връщам работещата версия", modules);
                work?.Draft(acceptedSource!, question);
                code = acceptedSource!; verifyingGap = false; pendingPatch = false; work?.SyncGenerated(code); continue;
            }
            if (result == null) work?.Mark("build", "fail");
            errors = string.Join("\n", build.log.Split('\n').Where(x => x.Contains("error ", StringComparison.OrdinalIgnoreCase)).Distinct().Take(6));
            diagnostic?.Invoke(errors.Length == 0 ? "Компилацията не успя. Виж build.log." : errors);
            if ((!errors.Contains("error CS") && !errors.Contains("error LP")) || System.Text.RegularExpressions.Regex.IsMatch(build.log, @"(?i)\berror (?:NETSDK|MSB|NU)\d+")) break;
            if (tries == 0) File.WriteAllText(Path.Combine(temp, "Program.original.txt"), code);
            var faults = result == null ? ReadFaults(build.log) : RuntimeFaults(code, result);
            var actualResult = result;
            bool changeLayout = result != null && layoutWatch.Observe(result.Failure);
            int syntax = SyntaxErrors(code);
            Record($"Компилатор • {faults.Length} диагностики в Program.cs · синтактични грешки {syntax}");
            int phase = RepairBook.Stage(result, syntax);
            int count = result?.FailCount ?? faults.Length;
            bool lost = RepairBook.Lost(bestTest, result) || result?.Failure == "Missing previously passing test coverage";
            bool accepted = !lost && (conditionBaseline == null || result != null && PreservedChecks(conditionBaseline, result));
            conditionBaseline = null;
            bool advanced = accepted && (phase < bestStage || phase == bestStage && (syntax < bestSyntax || syntax == bestSyntax && count < bestCount));
            bool retained = advanced || accepted && phase == bestStage && syntax == bestSyntax && count == bestCount;
            if (evaluated && !retained) learning.Record(code, false, false);
            if (evaluated)
            {
                string why = lost ? "Отпадна успешен тест" : phase > bestStage ? "Регресия" : advanced ? "Напредък" :
                    count > bestCount ? "Повече грешки" : faults.Select(f => f.Detail).SequenceEqual(bestFaults.Select(f => f.Detail)) ? "Същият проблем" : "Променена диагностика";
                Score(phase, count, !retained, why + (retained ? "" : " · връщам кода"), modules, RepairBook.Explain(bestFaults, faults));
            }
            Diagnostics.Decision(result != null ? 0 : syntax == 0 ? 1 : 2, count, advanced, retained);
            if (advanced) state.Progress(); else state.Stuck();
            if (retained)
            {
                baseline = modules;
                if (bestSyntax != int.MaxValue && syntax < bestSyntax) Record($"Синтаксис • {bestSyntax} → {syntax}. Запазвам поправката и проверявам останалите грешки.");
                stalled = advanced ? 0 : stalled + 1;
                bestCode = code; bestLog = build.log; bestErrors = errors; bestStage = phase; bestCount = count; bestSyntax = syntax; bestFaults = faults; bestTest = result;
            }
            else
            {
                stalled++;
                Record("Поправката не подобри проверките. Връщам предишната версия.");
                feedback = "Rejected change caused: " + string.Join(" | ", faults.Take(2).Select(f => f.Detail)) + ". Try a different minimal edit.";
                code = bestCode; errors = bestErrors; faults = bestFaults; result = bestTest; syntax = bestSyntax;
                work?.Draft(code, question); work?.SyncGenerated(code);
                if (lost) feedback = "Restore previously passing tests. " + feedback;
            }
            if(work?.AutoMode==true&&stalled>0&&stalled%3==0&&state.TeamSize>1){
                state.LayoutStrategy();
                tell("AUTO · няма напредък след проверка · "+state.Model);
            }
            if (changeLayout)
            {
                state.LayoutStrategy();
                feedback = "Repeated layout defect. Recalculate parent client bounds and sibling spacing after scaling. Avoid previous positions. " + actualResult!.Failure;
                tell("Три еднакви визуални дефекта · преизчислявам разположението · " + state.Model);
            }
            learning.Begin(code, faults, result);
            if (!changeLayout && tries < limit && learning.Recall() is { } learned && previous.Add(learned.Code))
            {
                state.Applied(); pendingPatch = true; code = learned.Code; author = "Памет";
                Diagnostics.Learned("replay");
                tell("Памет · повторно проверявам позната поправка · ред " + learned.Lines);
                patch?.Invoke(new(tries + 1, Preview: learned.Diff)); patch?.Invoke(new(tries + 1, Diff: learned.Diff, Source: code));
                Record(learned.Diff); compileMessage = "Компилирам след поправка от паметта…"; continue;
            }
            if (!changeLayout && tries < limit && (result != null ? UiEvidenceFix(code, result) : syntax > 0 ? StructuralFix(code, faults) : InferredFix(code, bestLog)) is { } automatic && !learning.FailedBefore(automatic.Code) && previous.Add(automatic.Code))
            {
                pendingPatch = true; state.Applied(); code = automatic.Code;
                tell("Roslyn · коригирам редове " + automatic.Lines);
                patch?.Invoke(new(tries + 1, Preview: automatic.Diff)); patch?.Invoke(new(tries + 1, Diff: automatic.Diff, Source: code));
                Record(automatic.Diff); compileMessage = "Компилирам след автоматичната поправка…"; continue;
            }
            if (!changeLayout && tries < limit && result != null && ConditionCandidates(code, result).FirstOrDefault(f => !previous.Contains(f.Code) && !learning.FailedBefore(f.Code)) is { } condition)
            {
                conditionBaseline = result;
                previous.Add(condition.Code); state.Applied(); pendingPatch = true; code = condition.Code;
                tell("Проверявам условието за въвеждане · ред " + condition.Lines);
                patch?.Invoke(new(tries + 1, Preview: condition.Diff)); patch?.Invoke(new(tries + 1, Diff: condition.Diff, Source: code));
                Record(condition.Diff); compileMessage = "Повтарям всички проверки на интерфейса…"; continue;
            }
            if (result?.Failure.StartsWith("Layout:") == true && tries < limit &&
               (changeLayout ? Reflow(code) : FixLayout(code, result.Failure)) is { } layout && !learning.FailedBefore(layout.Fix.Code) && previous.Add(layout.Fix.Code))
            {
                state.Applied(); pendingPatch = true; code = layout.Fix.Code;
                tell($"Проверени поправки {tries}/{limit} · коригирам подредбата на прозореца…");
                work?.Mark("repair", "active", "Проверявам променената подредба");
                patch?.Invoke(new(tries + 1, Preview: layout.Fix.Diff)); patch?.Invoke(new(tries + 1, Diff: layout.Fix.Diff, Source: code));
                File.AppendAllText(changes, layout.Fix.Diff);
                compileMessage = "Компилирам след визуалната поправка…"; continue;
            }
            if (actualResult?.Startup is { } startup)
            {
                Record(startup.Description);
                if (watch.Startup(startup)) Pause("Повторен неуспешен старт след поправка. " + startup.Description);
            }
            else if (actualResult != null) watch.Startup(null);
            if(tries<limit&&result==null&&stalled==0&&preferModules&&work!=null&&
               await IndependentFixes(code,faults,state.Candidates,question,tell,ct) is {} combined&&
               !learning.FailedBefore(combined.Code)&&previous.Add(combined.Code)){
                author=string.Join(", ",state.Candidates.Take(3));pendingPatch=true;state.Applied();
                patch?.Invoke(new(tries+1,Diff:combined.Diff,Source:combined.Code));
                code=combined.Code;Record(combined.Diff);compileMessage="Проверявам обединената поправка…";continue;
            }
            var plan = new PatchPlan(code, faults, tries > 0 || bestStage <= 2 || state.Level > 0, state.Level);
            var missingFields=result==null&&syntax==0?MissingFields.Find(code,faults):null;
            var fieldReviewers=new HashSet<string>();
            bool applied = false;
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                if (tries >= limit)
                {
                    tell($"Изчаквам избор след {tries} опита за поправка…");
                    var decision = decide?.Invoke(tries, rejected, bestErrors) ?? RepairDecision.Stop;
                    ct.ThrowIfCancellationRequested();
                    if (decision == RepairDecision.Stop) throw new OperationCanceledException(ct);
                    previous.Continue(); limit = previous.Limit;
                    if (decision == RepairDecision.Rewrite)
                    {
                        learning.Reset();
                        Record($"Разрешено пренаписване след {tries} опита.");
                        File.WriteAllText(Path.Combine(temp, $"Program.before-{tries}.txt"), bestCode);
                        code = bestCode; errors = bestErrors; await Generate(true);
                        if (string.IsNullOrWhiteSpace(code)) throw new InvalidDataException("Празен код. Запазен вариант в " + temp);
                        previous.Add(code); applied = true; testing = null;
                        compileMessage = "Компилирам пренаписания Program.cs…"; break;
                    }
                    Record($"Продължавам до {limit} опита без пренаписване.");
                }
                if (LinesOf(code).Length == 1) throw new InvalidOperationException("Program.cs е само един ред. Частична поправка по редове би заменила целия файл. Кодът е запазен в " + temp);
                if (!plan.Available) { Record("Няма подходящ ред за частична поправка."); break; }
                ct.ThrowIfCancellationRequested();
                var reviewer = state.Model;
                string reference = stalled > 0 && faults.Length > 0 ? await references.Find(faults[0].Detail, result, msg => { tell(msg); Record(msg); }, ct) : "";
                if (work != null && reference != "") reference = await work.Research(reference, ct);
                string history = learning.Hint + reference + previous.Context + RootContext(code,faults);
                var target = (result != null || state.Level == 2 || faults.Length >= 3 || faults.Any(f=>f.Detail.StartsWith("CS0103:")&&f.Detail.Contains("InitializeComponent")) || code.Contains("Controls.Clear(")) ? TargetMethod(code, faults, result) : null;
                int methodLine = target == null ? 0 : target.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                string issueKey = result?.Startup?.Reason.ToString() ?? faults.FirstOrDefault()?.Detail.Split(':')[0] ?? "unknown";
                bool declare=missingFields!=null&&fieldReviewers.Add(reviewer);
                bool scoped = !declare&&target?.Body is { CloseBraceToken.IsMissing: false } body && body.Span.Length < 14000 &&
                    (result?.Startup == null || state.Level >= 2) && watch.NewMethod(reviewer, methodLine, issueKey);
                if (!declare && !scoped && state.Level == 2 && faults.Length > 0 && (analyzed != code || analysisModel != reviewer))
                {
                    Record("Без напредък · анализ на цялата функция · " + reviewer);
                    Diagnostics.RepairMode(faults[0].Line, false, state.TeamSize, true);
                    analysis = await ReadFunction(code, faults[0], reviewer, tell, ct);
                    analyzed = code; analysisModel = reviewer;
                }
                int n = tries + 1; string lastProposal = ""; bool observed = false;
                string rows = plan.Where.Contains(',') ? "редове" : "ред";
                work?.Mark("repair", "active", $"{reviewer} · проверени поправки {tries}/{limit} · отхвърлени {rejected}"); tell($"{reviewer} · проверени поправки {tries}/{limit} · отхвърлени {rejected} · Program.cs · {rows} {plan.Where}…");
                patch?.Invoke(new(n, Preview: plan.Preview));
                try
                {
                    Fix fix;
                    Diagnostics.RepairMode(scoped ? methodLine : faults.FirstOrDefault()?.Line ?? 0, scoped, state.TeamSize);
                    if(declare){
                        var fields=missingFields!;
                        tell(reviewer+" · търся липсващи полета в "+fields.Owner.Identifier.Text+" · "+string.Join(", ",fields.Names));
                        var prompt="Fix C# CS0103 in a single-file .NET 10 application. Return ONLY the missing private instance field declarations as JSON strings keyed by exact identifier. Each value is one complete C# field with an initializer and semicolon. Infer types from usage. Use fully qualified types. No methods, statements, comments, or changes to existing lines. Return an empty string for uncertain fields.";
                        if(fields.IsForm)prompt="Identify missing Windows Forms control types from their names and use. Return only each control type name. Use an empty string for arrays, collections, methods, non-controls and uncertain types. No code.";
                        lastProposal=await Ask(reviewer,[new{role="system",content=prompt},new{role="user",content="Class: "+fields.Owner.Identifier.Text+"\nMissing: "+string.Join(", ",fields.Names)+"\nUses:\n"+fields.Context}],false,ct,part=>patch?.Invoke(new(n,Delta:part)),fields.Schema(),true);
                        fix=fields.Apply(code,lastProposal);
                    }
                    else if (scoped)
                    {
                        tell(reviewer + " · поправям само засегнатия метод · " + (target!.GetLocation().GetLineSpan().StartLinePosition.Line + 1));
                        fix = await RepairBody(reviewer, code, target, work?.Instructions is { Length: >0 } englishGoal ? englishGoal : question, Clip(errors, 420) + "\n" + Clip(history, 1200) + RuntimeDetails(result) + "\n" + feedback, ct, part => patch?.Invoke(new(n, Delta: part)));
                        lastProposal = fix.Diff;
                    }
                    else
                    {
                        var json = lastProposal = await Ask(reviewer, plan.Messages(history + (RuntimeDetails(result) ?? "") + "\n" + (state.Level == 2 ? analysis + "\n" : "") + BracketReport(ParseProgram(code)) + "\n" + feedback + " Attempt " + n + ". " + (new[] { "Check the root cause.", "Check surrounding lines and scope.", "Check types and signatures.", "Try another minimal implementation.", "Check control initialization and event wiring." })[stalled % 5], question), false, ct, part => patch?.Invoke(new(n, Delta: part)), plan.Schema(), true);
                        ct.ThrowIfCancellationRequested();
                        state.Observe(json); observed = true;
                        fix = plan.Apply(json);
                    }
                    ct.ThrowIfCancellationRequested();
                    if (learning.FailedBefore(fix.Code))
                    {
                        Diagnostics.Learned("avoided");
                        throw new InvalidDataException("Памет · този вариант вече е проверен и влоши резултата. Избери друг подход.");
                    }
                    if (!previous.Add(fix.Code)) throw new InvalidDataException("Този вариант вече е проверен. Еквивалентна поправка.");
                    author = reviewer;
                    state.Applied(); pendingPatch = true; code = fix.Code;
                    patch?.Invoke(new(n, Diff: fix.Diff, Source: code));
                    string changed = fix.Lines.Contains(',') ? "променени редове " : "променен ред ";
                    Record("Поправка " + n + " · " + changed + fix.Lines);
                    File.AppendAllText(changes, fix.Diff);
                    compileMessage = "Компилирам отново · " + changed + fix.Lines + "…";
                    work?.Mark("repair", "active", $"Проверявам промяната · проверени {tries}/{limit}"); feedback = ""; applied = true; break;
                }
                catch (Exception e) when (e is InvalidDataException or System.Text.Json.JsonException or HttpRequestException { StatusCode: System.Net.HttpStatusCode.BadRequest })
                {
                    var reason = e is InvalidDataException ? e.Message : e is HttpRequestException ? "Моделът отказа структурирания формат." : "Невалиден формат на поправката.";
                    stalled++;
                    patch?.Invoke(new(n, Diff: plan.Preview + "\n" + reason));
                    rejected++; Diagnostics.Rejection(e);
                    previous.Failed(reason + " " + Clip(lastProposal, 235));
                    Record($"Отхвърлено предложение • {reason} Проверени поправки • {tries}/{limit}");
                    feedback = "Copy old text exactly, use the correct editable line number and provide an actual change.";
                    if (e is HttpRequestException) throw;
                    feedback = reason + " " + feedback + " Avoid the previous proposal: " + Clip(lastProposal, 450);
                    if (!observed) state.Observe(lastProposal);
                    var switched = state.Reject(); Diagnostics.Repair(tries, rejected, state.Level, switched);
                    if (switched)
                    {
                        Record($"AUTO · 5 поредни невалидни предложения · {reviewer} → {state.Model}");
                        work?.Mark("repair", "active", "Поправки · " + state.Model);
                    }
                    if(watch.Invalid())Pause($"10 поредни невалидни предложения. Проверени поправки: {tries}. Последна причина: {reason} Следващ модел: {state.Model}.");
                    if (state.Level == 1) Record("Три еднакви предложения · разширявам до 24 реда от всяка страна.");
                    plan = new PatchPlan(code, faults, true, state.Level);
                }
            }
            if (!applied) break;
        }
        throw new Exception("Проверката не успя. Кодът и build.log са в " + temp + "\n" + errors + "\n" + (errors.Contains("error CS") || errors.Contains("error LP") ? "Пробвай с по-просто описание или без външни библиотеки." : install));
    }
}
