internal sealed record WorkspaceAction(string Title, string Group, Action Run);
internal sealed class WorkspaceCatalog
{
    readonly Dictionary<string, WorkspaceAction> actions = new(StringComparer.OrdinalIgnoreCase);
    public void Add(string title, string group, Action run) => actions.Add(title, new(title, group, run));
    public void Execute(string title) => actions[title].Run();
    public IEnumerable<WorkspaceAction> Find(string query)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return actions.Values.Where(item => words.All(term => (item.Title + " " + item.Group).Contains(term, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(item => item.Title.StartsWith(query, StringComparison.OrdinalIgnoreCase));
    }
}

partial class Pilot
{
    bool sidebarHidden;
    void ToggleSidebar()
    {
        if (!split.Panel2Collapsed) return;
        sidebarHidden = !sidebarHidden;
        strip.Visible = !sidebarHidden;
        input.Focus();
    }
    bool WorkspaceKey(Keys key)
    {
        if(key==(Keys.Control|Keys.Shift|Keys.R)){ShowPool();return true;}
        if (key == (Keys.Control | Keys.B) && split.Panel2Collapsed) { ToggleSidebar(); return true; }
        if (active != null) return false;
        if (key == (Keys.Control | Keys.Shift | Keys.L)) { ShowShelf(); return true; }
        if (key == (Keys.Control | Keys.Shift | Keys.E)) { OpenCanvas(); return true; }
        if (key == (Keys.Control | Keys.K)) { CommandPalette(); return true; }
        if (key == (Keys.Control | Keys.N))
        {
            if (input.TextLength == 0 && documents.Count == 0 && photo == null) { Detach(); RefreshThreads(); input.Focus(); }
            else status.Text = "Запази черновата или избери „Нов чат“ от менюто.";
            return true;
        }
        if (key == (Keys.Control | Keys.Oemcomma)) { InvokeAction("Настройки"); return true; }
        return false;
    }
    void CommandPalette()
    {
        if (active != null) return;
        using var d = ScheduleSheet(this, "Инструменти", 542);
        ScheduleLabel(d, "Търсене", 30, 75, 92, 16, true);
        var search = ScheduleField(d, new TextBox { Font = F(19), PlaceholderText = "Търси действие, инструмент или настройка…", BorderStyle = BorderStyle.None }, 127, 78, 582, 32);
        var results = ScheduleField(d, new ListBox { DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 46, BorderStyle = BorderStyle.None, IntegralHeight = false }, 24, 122, 696, d.Height - 176);
        ScheduleLabel(d, "↑ ↓   Избор                 Enter   Отвори                 Esc   Затвори", 27, d.Height - 43, 665, 14);
        d.Paint += (_, e) => e.Graphics.DrawLine(Pens.Gainsboro, 28, 112, 715, 112);
        results.DrawItem += (_, e) =>
        {
            if (e.Index < 0) return;
            var item = (WorkspaceAction)results.Items[e.Index];
            var selected = e.State.HasFlag(DrawItemState.Selected);
            var g = e.Graphics; var rect = e.Bounds;
            g.FillRectangle(Brushes.White, rect);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var brush = new SolidBrush(Color.FromArgb(234, 241, 255));
            if (selected) g.FillRoundedRectangle(brush, new Rectangle(1, rect.Top + 1, rect.Width - 4, rect.Height - 2), new Size(15, 15));
            var align = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix;
            TextRenderer.DrawText(g, item.Title, d.Font, new Rectangle(17, rect.Top, 415, rect.Height), selected ? blue : ink, align);
            TextRenderer.DrawText(g, item.Group, d.Font, new Rectangle(rect.Right - 221, rect.Top, 202, rect.Height), muted, align | TextFormatFlags.Right);
        };
        var empty = ScheduleLabel(d, "Няма съвпадения. Опитай с друга дума.", 36, 140, 640);
        void Filter()
        {
            results.BeginUpdate(); results.Items.Clear();
            foreach (var item in commands.Find(search.Text.Trim()))
            {
                if (item.Title == "Махни снимката" && photo == null) continue;
                results.Items.Add(item);
            }
            if (results.Items.Count > 0) results.SelectedIndex = 0;
            results.EndUpdate();
            results.Visible = results.Items.Count > 0; empty.Visible = results.Items.Count == 0;
        }
        string? chosen = null;
        void Choose()
        {
            if (results.SelectedItem is not WorkspaceAction action) return;
            chosen = action.Title; d.DialogResult = DialogResult.OK;
        }
        results.DisplayMember = nameof(WorkspaceAction.Title);
        results.MouseClick += (_, e) => { if (results.IndexFromPoint(e.Location) >= 0) Choose(); };
        search.TextChanged += (_, _) => Filter();
        d.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Choose(); }
            if (results.Items.Count > 0 && e.KeyCode is Keys.Up or Keys.Down)
            {
                e.SuppressKeyPress = true;
                results.SelectedIndex = Math.Clamp(results.SelectedIndex + (e.KeyCode == Keys.Down ? 1 : -1), 0, results.Items.Count - 1);
            }
        };
        d.Shown += (_, _) => search.Focus(); Filter();
        if (d.ShowDialog(this) == DialogResult.OK && chosen != null) InvokeAction(chosen);
    }
}
