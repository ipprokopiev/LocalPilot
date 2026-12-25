using System.Drawing.Drawing2D;

partial class Pilot
{
    static readonly Color canvas = Color.FromArgb(245, 247, 251);
    static readonly Color hairline = Color.FromArgb(222, 227, 236);
    sealed class QuietPanel : Panel
    {
        public QuietPanel() { DoubleBuffered = true; ResizeRedraw = true; }
    }
    static void Emblem(Graphics g, int x, int y, float radius)
    {
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias; g.TranslateTransform(x, y);
        using var gradient = new LinearGradientBrush(new PointF(-radius, -radius), new PointF(radius, radius), Color.FromArgb(0, 183, 255), Color.FromArgb(154, 75, 246));
        using var pen = new Pen(gradient, Math.Max(1f, radius * .048f));
        for (int i = 0; i < 24; i++)
        {
            g.DrawEllipse(pen, -radius, -radius * .51f, radius * 2, radius * 1.02f); g.RotateTransform(7.5f);
        }
        g.Restore(state);
    }
    sealed class LaunchTile(string glyph, Color color, string hint) : Key
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Color.White); g.SmoothingMode = SmoothingMode.AntiAlias;
            bool hot = Enabled && ClientRectangle.Contains(PointToClient(MousePosition));
            var rect = new Rectangle(2, 2, Width - 5, Height - 5);
            if (rect.Width < 20 || rect.Height < 20) return;
            using var brush = new SolidBrush(hot ? Color.FromArgb(MouseButtons == MouseButtons.Left ? 38 : 18, color) : canvas);
            using var pen = new Pen(Focused && ShowFocusCues ? blue : hot ? Color.FromArgb(100, color) : canvas, 1.3f);
            g.FillRoundedRectangle(brush, rect, new Size(29, 29)); g.DrawRoundedRectangle(pen, rect, new Size(29, 29));
            using var icon = new Font("Segoe MDL2 Assets", 20, GraphicsUnit.Pixel);
            using var caption = F(16, true); using var detail = F(14);
            var flags = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
            int left = Width < 200 ? 38 : 50;
            TextRenderer.DrawText(g, glyph, icon, new Rectangle(left - 34, 0, 29, Height), color, flags);
            TextRenderer.DrawText(g, Text, caption, new Rectangle(left, Height / 2 - 24, Width - left - 6, 25), ink, flags);
            TextRenderer.DrawText(g, hint, detail, new Rectangle(left, Height / 2, Width - left - 6, 24), muted, flags);
        }
    }
    void WelcomeLayout()
    {
        var actions = new[]{
            new LaunchTile("\uE8B7",blue,"Документ или скан"){Text="Прикачи файл"},
            new LaunchTile("\uE8F1",Color.Teal,"Търси във файлове"){Text="База знания"},
            new LaunchTile("\uE774",Color.FromArgb(101,75,210),"Отвори сайт"){Text="Браузър"},
            new LaunchTile("\uE943",Color.FromArgb(192,91,22),"Програма за Windows"){Text="Създай .exe"}
        };
        foreach (var tile in actions)
        {
            tile.Click += (_, _) => InvokeAction(tile.Text); tile.AccessibleName = tile.Text;
            welcome.Controls.Add(tile);
        }
        void Arrange()
        {
            int width = Math.Min(584, welcome.Width - 12);
            int top = (welcome.Height - 322) / 2;
            for (int i = 0; i < actions.Length; i++)
            {
                var tile = actions[i];
                tile.Visible = welcome.Height >= 330 && width >= 370;
                tile.SetBounds((welcome.Width - width) / 2 + i % 2 * (width / 2 + 3), top + 159 + i / 2 * 81, width / 2 - 3, 77);
            }
            welcome.Invalidate();
        }
        welcome.Resize += (_, _) => Arrange();
        welcome.Paint += (_, e) =>
        {
            int w = welcome.Width, h = welcome.Height;
            if (w < 100 || h < 50) return;
            bool room = h >= 330 && w >= 382;
            int y = (h - (room ? 322 : 130)) / 2;
            if (h >= 130) Emblem(e.Graphics, w / 2, y + 39, 34);
            using var title = F(w < 500 ? 24 : 31, true);
            TextRenderer.DrawText(e.Graphics, "Какво ще създадем днес?", title, new Rectangle(0, h < 130 ? h / 2 - 24 : y + 87, w, 48), ink,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        };
        Arrange();
    }
    void WorkspaceHeader(Panel header)
    {
        model.Visible = false; InitPicker();
        var toggle = Btn("\uE700"); toggle.Font = new Font("Segoe MDL2 Assets", 17, GraphicsUnit.Pixel);
        toggle.AccessibleName = "Странично меню"; toggle.Click += (_, _) => ToggleSidebar();
        tips.SetToolTip(toggle, "Покажи или скрий менюто  ·  Ctrl+B");
        tips.SetToolTip(reload, "Обнови моделите");
        var tools = Btn("Инструменти   Ctrl+K"); tools.Font = F(14, true); tools.ForeColor = ink;
        tools.Click += (_, _) => CommandPalette();
        tools.AccessibleName = "Инструменти"; tips.SetToolTip(tools, "Търси действие  ·  Ctrl+K");
        web.ForeColor = blue; web.Click += async (_, _) => await FindWeb(); tips.SetToolTip(web, "Търси в интернет");
        header.Controls.AddRange([toggle, picker, model, reload, web, tools]);
        void Arrange()
        {
            int w = header.ClientSize.Width;
            toggle.Visible = split.Panel2Collapsed; toggle.SetBounds(0, 3, 40, 38);
            int x = split.Panel2Collapsed ? 49 : 0;
            picker.Left = x; reload.SetBounds(x + 259, 3, 38, 38);
            bool full = w - x >= 585;
            tools.Text = full ? "Инструменти   Ctrl+K" : w - x >= 483 ? "Инструменти" : "•••";
            int size = full ? 180 : w - x >= 483 ? 124 : 42;
            tools.SetBounds(w - size, 3, size, 38);
            web.Visible = tools.Left - x >= 350; web.Text = full ? "Търси ↗" : "⌕";
            web.SetBounds(tools.Left - (full ? 106 : 48), 3, full ? 98 : 41, 38);
        }
        header.Resize += (_, _) => Arrange();
        split.Layout += (_, _) => Arrange(); Arrange();
    }
    void ComposerFrame(Panel box)
    {
        box.Paint += (_, e) =>
        {
            if (box.Width < 30) return;
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = new Rectangle(3, 3, box.Width - 7, box.Height - 7);
            using var halo = new Pen(input.Focused ? Color.FromArgb(23, blue) : Color.FromArgb(10, ink), 5);
            using var line = new Pen(input.Focused ? Color.FromArgb(119, 163, 247) : hairline, 1.35f);
            g.DrawRoundedRectangle(halo, rect, new Size(36, 36)); g.DrawRoundedRectangle(line, rect, new Size(36, 36));
        };
        input.GotFocus += (_, _) => box.Invalidate(); input.LostFocus += (_, _) => box.Invalidate();
        void ResizeComposer()
        {
            if (box.Width < 120 || box.IsDisposed) return;
            int lines = input.TextLength == 0 ? 1 : input.GetLineFromCharIndex(input.TextLength) + 1;
            int extra = Math.Clamp(lines - 1, 0, 3) * 23;
            int target = 142 + extra + (documents.Count == 0 ? 0 : 44);
            if (box.Height != target) box.Height = target;
        }
        input.TextChanged += (_, _) => ResizeComposer(); box.Resize += (_, _) => ResizeComposer();
        documentStrip.VisibleChanged += (_, _) => ResizeComposer();
        send.TextChanged += (_, _) => send.BackColor = send.Text == "Стоп" ? Color.FromArgb(189, 46, 68) : blue;
    }
    void WorkspaceFooter(Panel footer)
    {
        resourceBar.Dock = usageButton.Dock = DockStyle.None;
        contextKey.Font=F(13,true);contextKey.ForeColor=Color.FromArgb(86,55,171);contextKey.BackColor=Color.FromArgb(242,239,255);
        footer.Controls.AddRange([usageButton, resourceBar,contextKey]);
        void Arrange()
        {
            int w = footer.Width;
            bool row = w >= 792;
            footer.Height = row ? 32 : 55;
            contextKey.SetBounds(0,1,128,27);
            usageButton.SetBounds(131, 1, Math.Max(1,(row ? w * 55 / 100 : w)-131), 26);
            resourceBar.SetBounds(row ? usageButton.Right : 0, row ? 1 : 27, row ? w - usageButton.Right : w, 26);
        }
        footer.Resize += (_, _) => Arrange(); Arrange();
    }
}
