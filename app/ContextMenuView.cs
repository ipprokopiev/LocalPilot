partial class Pilot
{
    void OpenContext()
    {
        if (active != null) { status.Text = "Изчакай края на задачата, за да промениш паметта."; return; }
        using var d = ScheduleSheet(this, "Памет и контекст", 656);
        var tabs = new[] { "Последна заявка", "Спомени", "База знания" };
        var panels = tabs.Select(_ => ScheduleField(d, new Panel { AutoScroll = true }, 26, 123, 695, d.Height - 195)).ToArray();
        var buttons = tabs.Select((x, i) => ScheduleField(d, Btn(x), 26 + i * 230, 68, 222, 39)).ToArray();
        void Tab(int index)
        {
            for (int i = 0; i < tabs.Length; i++)
            {
                panels[i].Visible = i == index;
                buttons[i].BackColor = i == index ? blue : soft;
                buttons[i].ForeColor = i == index ? Color.White : ink;
            }
        }
        for (int i = 0; i < tabs.Length; i++) { int index = i; buttons[i].Click += (_, _) => Tab(index); }
        var bottom = ScheduleLabel(d, "„Запази“ записва локално без криптиране.", 25, d.Height - 61, 422, 14);
        var cancel = ScheduleField(d, Btn("Отказ"), 452, d.Height - 63, 111, 40); cancel.DialogResult = DialogResult.Cancel;
        var apply = ScheduleField(d, Btn("Запази"), 573, d.Height - 63, 143, 40); apply.BackColor = blue; apply.ForeColor = Color.White;
        CheckBox Option(Panel panel, string title, bool value, int y) => ScheduleField(panel, new CheckBox { Text = title, Checked = value, Font = F(16, true) }, 4, y, 659, 34);
        var overview = panels[0];
        var summary = Option(overview, "Автоматично резюме на дългите разговори", contextOptions.Summarize, 1);
        ScheduleLabel(overview, "Подбира важни изречения от по-старите съобщения в този чат.", 4, 38, 657);
        var last = UsageRows().LastOrDefault(r => r.Chat == ChatKey);
        ScheduleLabel(overview, last == null ? "Няма отчетени токени в този чат." : $"{last.Model}   ·   {last.Input:N0} вход   ·   {last.Output:N0} изход" +
            (last.Capacity > 0 ? $"   ·   {last.Capacity:N0} капацитет" : ""), 4, 84, 655, 16, true);
        ScheduleField(overview, new RichTextBox
        {
            ReadOnly = true,
            DetectUrls = false,
            BorderStyle = BorderStyle.None,
            BackColor = soft,
            Text = contextReport != "" && contextChat == ChatKey ? contextReport : "Няма допълнителен контекст за показване. Справката е за текущата сесия."
        }, 5, 124, 659, 300);
        var notes = panels[1];
        var remember = Option(notes, "Използвай запазените спомени и разреши „Запомни …“", contextOptions.Remember, 1);
        ScheduleLabel(notes, "Изключването спира използването и добавянето. Данните остават на диска.", 5, 38, 662, 14);
        var scopes = ScheduleChoice(notes, book == null ? ["Всички разговори"] : ["Всички разговори", "Проект · " + book.Title], 5, 78, 408, book == null ? 0 : 1);
        var add = ScheduleField(notes, Btn("+ Добави"), 428, 73, 112, 37);
        var remove = ScheduleField(notes, Btn("Изтрий"), 550, 73, 117, 37); remove.ForeColor = Color.Firebrick;
        var items = ScheduleField(notes, new ListBox { IntegralHeight = false, HorizontalScrollbar = true, BorderStyle = BorderStyle.None, BackColor = soft }, 6, 128, 661, 146);
        ScheduleLabel(notes, "Избери спомен и редактирай текста. До 1000 знака на запис.", 5, 282, 658, 14);
        var editor = ScheduleField(notes, new TextBox { Multiline = true, MaxLength = 1000, ScrollBars = ScrollBars.Vertical }, 6, 315, 661, 106);
        var facts = contextOptions.Facts.ToList();
        string Scope() => scopes.SelectedIndex == 1 ? book!.Id : "";
        Fact? selected = null;
        void Fill(Guid? target = null)
        {
            selected = null; items.Items.Clear();
            foreach (var fact in facts.Where(f => f.Project == Scope())) items.Items.Add(fact);
            items.SelectedIndex = items.Items.Count == 0 ? -1 : Math.Max(0, items.Items.Cast<Fact>().ToList().FindIndex(f => f.Id == target));
            if (items.SelectedIndex < 0) { editor.Clear(); editor.Enabled = remove.Enabled = false; }
        }
        items.DisplayMember = nameof(Fact.Text);
        items.SelectedIndexChanged += (_, _) =>
        {
            selected = items.SelectedItem as Fact;
            editor.Text = selected?.Text ?? "";
            editor.Enabled = selected != null && remember.Checked; remove.Enabled = selected != null;
        };
        editor.TextChanged += (_, _) =>
        {
            if (selected == null || editor.Text == selected.Text) return;
            int n = facts.FindIndex(f => f.Id == selected.Id);
            if (n >= 0) facts[n] = selected = selected with { Text = editor.Text };
        };
        editor.Leave += (_, _) => { if (selected != null && items.SelectedIndex >= 0) items.Items[items.SelectedIndex] = selected; };
        scopes.SelectedIndexChanged += (_, _) => Fill();
        remember.CheckedChanged += (_, _) => { editor.Enabled = selected != null && remember.Checked; add.Enabled = remember.Checked; };
        add.Enabled = remember.Checked;
        add.Click += (_, _) => { var fact = new Fact(Guid.NewGuid(), "", Scope()); facts.Add(fact); Fill(fact.Id); editor.Focus(); };
        remove.Click += (_, _) => { if (selected != null) { facts.RemoveAll(f => f.Id == selected.Id); Fill(); } };
        Fill();
        var library = panels[2];
        var automatic = Option(library, "Търси автоматично в базата при чат и създаване на документи", contextOptions.Automatic, 0);
        ScheduleLabel(library, OnLan?"LAN · Избраните откъси се изпращат към "+api.BaseAddress:"Само за локални модели. Текстът и пътищата се пазят без криптиране.", 4, 34, 662, 14);
        var models = profiles.Where(x => x.Caps.Contains("embedding")).Select(x => x.Id).ToList();
        if (contextOptions.VectorModel != "" && !models.Contains(contextOptions.VectorModel)) models.Add(contextOptions.VectorModel);
        models.Insert(0, "Само по думи");
        ScheduleLabel(library, "Търсене по смисъл", 4, 79, 209, 16, true);
        var vector = ScheduleChoice(library, models.ToArray(), 215, 79, 449, models.IndexOf(contextOptions.VectorModel));
        ScheduleLabel(library, OnLan?"LAN · Търсене по думи и вече изчислени локални вектори.":"Ако моделът липсва, използвам думи. Инсталиране от Настройки → Каталог.", 4, 111, 667, 14);
        ScheduleLabel(library, "Наблюдавани папки", 4, 161, 231, 16, true);
        var include = ScheduleField(library, Btn("+ Папка"), 403, 157, 120);
        var drop = ScheduleField(library, Btn("Спри"), 536, 157, 129);
        var folders = ScheduleField(library, new ListBox { IntegralHeight = false, HorizontalScrollbar = true, BorderStyle = BorderStyle.None, BackColor = soft }, 5, 209, 660, 99);
        folders.Items.AddRange(contextOptions.Folders);
        include.Click += (_, _) =>
        {
            using var picker = new FolderBrowserDialog { UseDescriptionForTitle = true, Description = "Автоматично индексиране на папката и подпапките" };
            if (picker.ShowDialog(d) != DialogResult.OK) return;
            if (!folders.Items.Cast<string>().Contains(picker.SelectedPath, StringComparer.OrdinalIgnoreCase)) folders.Items.Add(picker.SelectedPath);
        };
        drop.Click += (_, _) => { if (folders.SelectedIndex >= 0) folders.Items.RemoveAt(folders.SelectedIndex); };
        ScheduleLabel(library, "Проверявам папките и подпапките всяка минута при свободно приложение.", 4, 317, 662, 14);
        ScheduleLabel(library, "До 500 файла на папка. Спирането запазва вече добавените източници.", 4, 342, 662, 14);
        ScheduleLabel(library, watchStatus == "" ? "Няма проверка в тази сесия." : watchStatus, 4, 383, 659, 14, true);
        apply.Click += (_, _) =>
        {
            try
            {
                StoreOptions(contextOptions with
                {
                    Summarize = summary.Checked,
                    Remember = remember.Checked,
                    Automatic = automatic.Checked,
                    VectorModel = vector.SelectedIndex == 0 ? "" : models[vector.SelectedIndex],
                    Folders = folders.Items.Cast<string>().ToArray(),
                    Facts = facts.Where(f => !string.IsNullOrWhiteSpace(f.Text)).ToList()
                });
                d.DialogResult = DialogResult.OK;
            }
            catch (Exception e) { bottom.Text = e.Message; bottom.ForeColor = Color.Firebrick; }
        };
        Tab(0);
        if (d.ShowDialog(this) == DialogResult.OK) { status.Text = "Настройките на паметта са записани."; _ = UpdateWatched(); }
    }
}
