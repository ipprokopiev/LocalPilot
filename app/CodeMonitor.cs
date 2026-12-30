using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

partial class Pilot
{
    sealed class CodeKey : Key
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Parent?.BackColor ?? Color.White);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            bool hot = Enabled && ClientRectangle.Contains(PointToClient(MousePosition));
            bool pressed = hot && MouseButtons == MouseButtons.Left;
            var tone = !Enabled ? muted : Text == "Към чата"
               ? pressed ? Color.FromArgb(83, 32, 158) : hot ? Color.FromArgb(101, 44, 189) : Color.FromArgb(120, 58, 208)
               : pressed ? Color.FromArgb(4, 81, 73) : hot ? Color.FromArgb(0, 103, 88) : BackColor;
            using var brush = new SolidBrush(tone);
            g.FillRoundedRectangle(brush, new Rectangle(1, 1, Width - 8, Height - 2), new Size(12, 12));
            using var pen = new Pen(ForeColor, 1.8f) { LineJoin = System.Drawing.Drawing2D.LineJoin.Round, StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round };
            int x = 23, y = Height / 2;
            if (Text == "Виж кода")
            {
                g.DrawLines(pen, new Point[] { new(x - 5, y - 5), new(x - 10, y), new(x - 5, y + 5) });
                g.DrawLine(pen, x + 2, y - 7, x - 2, y + 7);
                g.DrawLines(pen, new Point[] { new(x + 5, y - 5), new(x + 10, y), new(x + 5, y + 5) });
            }
            else
            {
                g.DrawRoundedRectangle(pen, new Rectangle(x - 9, y - 7, 18, 13), new Size(4, 4));
                g.DrawLines(pen, new Point[] { new(x - 6, y + 6), new(x - 6, y + 10), new(x - 1, y + 6) });
                g.DrawLine(pen, x - 4, y - 2, x + 4, y - 2); g.DrawLine(pen, x - 4, y + 2, x + 1, y + 2);
            }
            TextRenderer.DrawText(g, Text, Font, new Rectangle(37, 0, Width - 49, Height), ForeColor, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.HorizontalCenter);
            if (Focused && ShowFocusCues) g.DrawRoundedRectangle(pen, new Rectangle(4, 4, Width - 14, Height - 8), new Size(9, 9));
        }
    }
    readonly Button watchCode = new CodeKey { Text = "Виж кода" };
    readonly Panel monitorPane = new() { Dock = DockStyle.Fill, Visible = false, BackColor = Color.White, Padding = new(0, 0, 0, 10) };
    readonly Label phaseLabel = new() { Dock = DockStyle.Top, Height = 29, Font = F(17, true), AutoEllipsis = true };
    readonly Label metrics = new() { Dock = DockStyle.Top, Height = 32, Font = F(14), ForeColor = muted, AutoEllipsis = true };
    readonly RichTextBox liveEditor = new() { Dock = DockStyle.Fill, ReadOnly = true, DetectUrls = false, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 15, GraphicsUnit.Pixel), BackColor = Color.FromArgb(25, 31, 44), ForeColor = Color.FromArgb(224, 235, 255), WordWrap = false, ScrollBars = RichTextBoxScrollBars.ForcedBoth, HideSelection = false };
    readonly RichTextBox eventsBox = new() { Dock = DockStyle.Bottom, Height = 85, ReadOnly = true, BorderStyle = BorderStyle.None, DetectUrls = false, BackColor = Color.White, ForeColor = muted, Font = F(14) };
    readonly CheckBox followCode = new() { Text = "Следвай кода", Checked = true, AutoSize = true, Font = F(14), Top = 11 };
    readonly ComboBox attempts = new() { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, Width = 178, Top = 7, Font = F(14) };
    readonly List<System.Text.StringBuilder> versions = new();
    readonly Stopwatch buildClock = new();
    TimeSpan lastChunk;
    string stage = "", builderName = "";
    bool receiving, building;
    int received;
    string Stamp() => buildClock.Elapsed.ToString(@"hh\:mm\:ss");
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SendMessageW")]
    static extern nint SendScroll(nint window, uint message, nint command, nint data);
    readonly System.Windows.Forms.Timer codeFrame = new() { Interval = 50 };
    int displayedAttempt = -1, displayedLength;
    bool alignTail;
    void FollowTail()
    {
        if (Disposing || IsDisposed || !followCode.Checked || !liveEditor.Visible) return;
        alignTail = true; codeFrame.Start();
    }
    void PaintCode(bool reload = false)
    {
        codeFrame.Stop();
        if (Disposing || IsDisposed || !liveEditor.Visible || !liveEditor.IsHandleCreated) return;
        if (!reload && !followCode.Checked) return;
        int n = attempts.SelectedIndex;
        if (n < 0 || n >= versions.Count) return;
        var source = versions[n];
        reload |= n != displayedAttempt || source.Length < displayedLength;
        int end = source.Length;
        if (end > 0 && char.IsHighSurrogate(source[end - 1])) end--;
        if (!reload && end == displayedLength && !alignTail) return;
        bool align = alignTail || reload; alignTail = false;
        var hwnd = liveEditor.Handle;
        const uint WM_SETREDRAW = 11, WM_VSCROLL = 0x115, WM_HSCROLL = 0x114;
        // Apply the new text and the final viewport in a single paint.
        SendScroll(hwnd, WM_SETREDRAW, 0, 0);
        try
        {
            if (reload)
            {
                liveEditor.Text = source.ToString(0, end);
                if (diffIndexes.Contains(n)) HighlightChanges();
            }
            else if (end > displayedLength)
            {
                int start = displayedLength;
                if (start > 0 && source[start - 1] == '\r' && source[start] == '\n') start++;
                if (end > start) liveEditor.AppendText(source.ToString(start, end - start));
            }
            displayedAttempt = n; displayedLength = end;
        }
        finally
        {
            SendScroll(hwnd, WM_SETREDRAW, 1, 0);
            // RichEdit recalculates its scroll range only when drawing is re-enabled.
            if (followCode.Checked)
            {
                var last = liveEditor.GetPositionFromCharIndex(liveEditor.TextLength);
                if (align || last.Y < 0 || last.Y + liveEditor.Font.Height > liveEditor.ClientSize.Height)
                    SendScroll(hwnd, WM_VSCROLL, 7, 0);
                if (liveEditor.GetPositionFromCharIndex(0).X < 0) SendScroll(hwnd, WM_HSCROLL, 6, 0);
            }
            liveEditor.Invalidate();
        }
    }
    void MountMonitor()
    {
        codeFrame.Tick += (_, _) => PaintCode();
        Disposed += (_, _) => codeFrame.Dispose();
        liveEditor.ClientSizeChanged += (_, _) => FollowTail();
        liveEditor.VisibleChanged += (_, _) => FollowTail();
        watchCode.Visible = false; watchCode.Width = 134; watchCode.Dock = DockStyle.Right; watchCode.ForeColor = Color.White; watchCode.BackColor = Color.FromArgb(0, 122, 103);
        watchCode.Click += (_, _) => ToggleView(!monitorPane.Visible);
        var controls = new QuietPanel { Dock = DockStyle.Top, Height = 46 };
        metrics.ForeColor = Color.FromArgb(65, 84, 124); phaseLabel.Font = F(19, true);
        var requests=Btn("Заявки");requests.SetBounds(336,1,112,36);requests.Click+=(_,_)=>ShowRequests();
        controls.Controls.AddRange([attempts, followCode,requests]); followCode.Left = 192;
        var surface = new Surface { Dock = DockStyle.Fill, Tint = liveEditor.BackColor, BackColor = Color.White, Padding = new(16, 14, 10, 14) };
        surface.Controls.Add(liveEditor);
        var activity = new Label { Dock = DockStyle.Bottom, Text = "Действия по задачата", ForeColor = ink, Font = F(15, true), Height = 36, TextAlign = ContentAlignment.MiddleLeft };
        monitorPane.Controls.AddRange([surface, activity, eventsBox, controls, metrics, phaseLabel]);
        attempts.SelectedIndexChanged += (_, _) => ShowAttempt();
        followCode.CheckedChanged += (_, _) => { if (followCode.Checked) FollowTail(); else codeFrame.Stop(); };
        liveEditor.MouseWheel += (_, e) => { if (e.Delta > 0) followCode.Checked = false; };
        liveEditor.MouseDown += (_, _) => followCode.Checked = false;
        monitorPane.Resize += (_, _) => eventsBox.Height = Math.Clamp(monitorPane.Height / 6, 46, 116);
    }
    string? codePlan;
    void EnableCode()
    {
        codePlan = live?.key;
        watchCode.Visible = monitorPane.Visible || feedFailed || codePlan == null;
    }
    void ToggleView(bool show)
    {
        chat.Visible = !show && !feedFailed; log.Visible = !show && feedFailed; monitorPane.Visible = show;
        watchCode.Text = show ? "Към чата" : "Виж кода";
        watchCode.Visible = show || feedFailed || codePlan == null;
        if (building) RefreshMonitor();
        if (show) { if (attempts.SelectedIndex < 0 && versions.Count > 0) attempts.SelectedIndex = versions.Count - 1; else ShowAttempt(); }
    }
    void ShowAttempt() => PaintCode(true);
    void Journal(string text)
    {
        jobTrace.Value?.Line(text);
        eventsBox.AppendText(Stamp() + "   " + text + "\n"); eventsBox.Select(eventsBox.TextLength, 0); eventsBox.ScrollToCaret();
    }
    void ResetMonitor()
    {
        codeFrame.Stop(); displayedAttempt = -1; displayedLength = 0; alignTail = false;
        if (codePlan != null) { codePlan = null; Post(new { kind = "clearCode" }); }
        watchCode.Visible = monitorPane.Visible = false; watchCode.Text = "Виж кода"; attempts.Items.Clear();
        versions.Clear(); diffIndexes.Clear(); inPatch = false; liveEditor.Clear(); eventsBox.Clear(); followCode.Checked = true; received = 0;
    }
    void StartMonitor(string name, string check = "Проверявам .NET 10 SDK…")
    {
        ResetMonitor(); building = true; builderName = name; buildClock.Restart(); EnableCode();
        Journal("Модел • " + name); SetStage(check);
    }
    void SetStage(string text, bool writing = false)
    {
        if (IsDisposed) return;
        receiving = writing; stage = text;
        if (writing)
        {
            versions.Add(new()); received = 0; lastChunk = buildClock.Elapsed;
            attempts.Items.Add(versions.Count == 1 ? "Program.cs  ·  начало" : "Program.cs  ·  резервен"); attempts.SelectedIndex = versions.Count - 1;
        }
        Journal(text);
        if (building) { if (live != null && !feedFailed) live.Show(text); else Say("LocalPilot", text, step: true); }
        RefreshMonitor();
    }
    void RefreshMonitor()
    {
        var gap = (int)(buildClock.Elapsed - lastChunk).TotalSeconds;
        var wait = received == 0 ? "Първи текст още няма" : $"{received:N0} символа";
        var state = receiving ? wait + "   ·   " + (received == 0 ? "чакане " + gap + " сек." : gap == 0 ? (inPatch ? "получавам поправка" : "получавам код") : "пауза " + gap + " сек.") : received > 0 ? $"{received:N0} символа" : builderName;
        phaseLabel.Text = stage;
        metrics.Text = Stamp() + "   ·   " + state;
        metrics.ForeColor = receiving && gap >= 30 ? Color.SaddleBrown : muted;
        Post(new { kind = "buildProgress", text = metrics.Text, waiting = receiving && gap >= 30, done = !building });
        if (building) { status.Text = monitorPane.Visible ? (receiving && gap >= 30 ? "Няма нов текст от модела. Може още да обработва заявката." : "Към чата връща разговора, без да спира задачата.") : receiving ? metrics.Text : Stamp() + "   ·   " + stage; }
    }
    void StreamPart(string part)
    {
        if (IsDisposed || part.Length == 0) return;
        received += part.Length; lastChunk = buildClock.Elapsed;
        versions[^1].Append(part);
        if (monitorPane.Visible && attempts.SelectedIndex < 0) { attempts.SelectedIndex = versions.Count - 1; return; }
        if (monitorPane.Visible && attempts.SelectedIndex == versions.Count - 1 && followCode.Checked)
        {
            codeFrame.Start();
        }
    }
    void EndMonitor(string outcome)
    {
        if (!building || IsDisposed) return;
        PaintCode();
        buildClock.Stop(); building = false; SetStage(outcome);
    }
}
