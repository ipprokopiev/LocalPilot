using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

partial class Pilot
{
    readonly WorkspaceCatalog commands = new();
    void SetupCommands()
    {
        archive = Path.Combine(root, "Chats"); Directory.CreateDirectory(archive);
        void Add(string title, Action fn) => commands.Add(title, "Чат", fn);
        Add("Прикачи файл", () =>
        {
            using var f = new OpenFileDialog { Multiselect = true, Filter = "Документи, код и снимки|" + DocumentPatterns + ";" + FilePatterns + ";" + ScanPatterns + "|Документи|" + DocumentPatterns + "|Снимки и сканове|" + ScanPatterns };
            if (f.ShowDialog() != DialogResult.OK) return;
            AttachFiles(f.FileNames);
        });
        Add("Махни снимката", () => { ClearAttachment(); status.Text = dir; input.Focus(); });
        Add("История", () =>
        {
            using var f = new OpenFileDialog { InitialDirectory = archive, Filter = "Чатове|*.json" };
            if (f.ShowDialog() != DialogResult.OK) return;
            var turns = ReadChat(f.FileName);
            if (turns.Count == 0) throw new Exception("Невалиден чат.");
            projectChosen = false; dir = DefaultFolder; ClearChat(); ResetFeed(); history = turns; save.Checked = true;
            if (Path.GetDirectoryName(f.FileName) == archive) current = f.FileName;
            RestoreBuild(); if (recentApp != null) TrackFolder(recentApp, originalGoal); else SaveBook(true); foreach (var t in history) Replay(t);
        });
        Add("Копирай отговора", () => { if (history.Count > 0) Clipboard.SetText(history.Last().content); });
        Add("Запази кода", () =>
        {
            if (history.Count == 0) return;
            var m = System.Text.RegularExpressions.Regex.Match(history.Last().content, @"(?s)\x60{3}[^\n]*\n(.*?)\x60{3}");
            if (!m.Success) throw new Exception("Няма кодов блок в последния отговор.");
            using var f = new SaveFileDialog { FileName = "code.txt", Filter = "Всички файлове|*.*" };
            if (f.ShowDialog() == DialogResult.OK) File.WriteAllText(f.FileName, m.Groups[1].Value);
        });
        Add("Редактирай въпроса", () => { if (history.Count >= 2) input.Text = history[^2].content; input.Focus(); });
        Add("Експорт", () => { using var f = new SaveFileDialog { Filter = "Markdown|*.md", FileName = "Chat.md" }; if (f.ShowDialog() == DialogResult.OK) File.WriteAllText(f.FileName, log.Text); });
        input.MaxLength = 200000;
        commands.Add("MCP · външни инструменти","Настройки",()=>ShowMcp(this));
        commands.Add("Canvas · работно пространство","Файлове",()=>OpenCanvas());
        foreach(var entry in FileCommands)commands.Add(entry.Label, "Файлове",()=>UseFileCommand(entry.Prefix));
        commands.Add("Режим на агента", "Настройки",()=>{var menu=new ContextMenuStrip();menu.Items.Add(AutonomyMenu());menu.Closed+=(_,_)=>BeginInvoke((Action)menu.Dispose);menu.Show(input,new Point(0,0));});
        commands.Add("Памет и контекст", "Настройки", OpenContext);
        commands.Add("База знания", "Библиотека", ShowKnowledge);
        commands.Add("Моите проекти", "Проекти", ShowProjects);
        commands.Add("Версии и Git", "Проекти", ShowVersions);
        commands.Add("Избери проект", "Проекти", () => ChooseProject());
        commands.Add("Създай .exe", "Проекти", () => Prefix("/exe "));
        commands.Add("Редактирай проект", "Проекти", () =>
        {
            if (recentApp == null && !projectChosen && !ChooseProject()) return;
            if (!IsEdit(input.Text)) Prefix("/edit ");
            input.Focus(); status.Text = "Опиши промяната в " + dir + " и натисни Enter.";
        });
        commands.Add("Тествай проект", "Проекти", () =>
        {
            if (recentApp == null && !projectChosen && !ChooseProject()) return;
            if (!IsTest(input.Text)) Prefix("/test ");
            input.Focus();
        });
        commands.Add("Браузър", "Интернет", () => OpenBrowser());
        commands.Add("Уеб агент", "Интернет", () => { OpenBrowser(); Prefix("/web "); });
        commands.Add("Windows и приложения", "Система", () => Prefix("/pc "));
        commands.Add("График", "Автоматизация", () => ShowSchedules(this));
        commands.Add("Библиотека · инструменти и разширения","Инструменти",()=>ShowShelf());
        commands.Add("Умения", "Инструменти", () => ShowSkills(this));
        commands.Add("Демонстрации · запиши и повтори","Инструменти",async()=>await ShowDemos());
        commands.Add("Разпределена работа · LAN","Инструменти",()=>ShowNodes(this));
        commands.Add("Екип от AI агенти", "Инструменти", ShowAgents);
        commands.Add("Памет за поправки", "Проекти", ShowLearning);
        commands.Add("Настройки", "Модели", () => _ = OpenSettings());
        commands.Add("Диагностика и логове", "Система", ShowReport);
        commands.Add("Статистика на токените", "Система", ShowUsage);
        commands.Add("Ресурси", "Система", ShowResources);
        foreach (var (format, cmd) in new[] { ("Word", "word"), ("Excel", "excel"), ("PDF", "pdf"), ("PowerPoint", "pptx") })
            commands.Add("Създай " + format, "Документи", () => Prefix("/" + cmd + " създай "));
    }
    void Prefix(string prefix)
    {
        if (!input.Text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) input.Text = prefix + input.Text;
        input.Focus(); input.SelectionStart = input.TextLength;
        status.Text = "Допълни задачата и натисни Enter.";
    }
    void InvokeAction(string title)
    {
        if (active != null) return;
        try { commands.Execute(title); } catch (Exception e) { Inform(e.Message, true); }
    }
}
