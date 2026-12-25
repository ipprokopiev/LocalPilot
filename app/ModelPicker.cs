using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

partial class Pilot
{
    sealed class Picker : Button
    {
        public string TagText = "";
        public bool Expanded, AutoMode;
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Color.White); g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            bool hot = Enabled && (Expanded || ClientRectangle.Contains(PointToClient(MousePosition)));
            if (AutoMode) { PaintAuto(g, Width, Height, true, hot || Focused && ShowFocusCues, true, TagText); return; }
            var r = new Rectangle(1, 1, Width - 3, Height - 3);
            using var fill = new SolidBrush(hot ? Color.FromArgb(230, 239, 255) : Color.FromArgb(244, 246, 251));
            using var edge = new Pen(Expanded || Focused && ShowFocusCues ? blue : Color.FromArgb(222, 228, 240), 1.25f);
            g.FillRoundedRectangle(fill, r, new Size(15, 15)); g.DrawRoundedRectangle(edge, r, new Size(15, 15));
            DrawBrand(g, Text, 25, Height / 2, 25);
            using var face = F(16, true); using var small = F(13, true);
            var align = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
            int w = TagText == "" ? 0 : Math.Min(65, TextRenderer.MeasureText(TagText, small).Width + 10);
            TextRenderer.DrawText(g, Text, face, new Rectangle(47, 0, Width - 88 - w, Height), Enabled ? ink : muted, align);
            if (w > 0)
            {
                var badge = new Rectangle(Width - 35 - w, 11, w, 22);
                using var tint = new SolidBrush(Color.FromArgb(222, 232, 255));
                g.FillRoundedRectangle(tint, badge, new Size(8, 8)); TextRenderer.DrawText(g, TagText, small, badge, Color.FromArgb(42, 84, 169), align | TextFormatFlags.HorizontalCenter);
            }
            using var arrow = new Pen(muted, 1.8f) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round };
            int y = Expanded ? 24 : 20; g.DrawLines(arrow, new Point[] { new(Width - 24, y), new(Width - 19, 44 - y), new(Width - 14, y) });
        }
    }
    Picker picker = new() { Cursor = Cursors.Hand, AccessibleName = "Избери модел", Enabled = false, Text = "Зареждане…" };
    sealed class ModelMenu : ContextMenuStrip
    {
        sealed class Frame : ToolStripProfessionalRenderer { protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) { } }
        public ModelMenu() { Renderer = new Frame(); MinimumSize = new Size(252, 0); ShowImageMargin = ShowCheckMargin = ShowItemToolTips = false; Padding = new Padding(5); BackColor = Color.White; DropShadowEnabled = true; }
        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e); if (Width < 24 || Height < 24) return;
            using var path = new System.Drawing.Drawing2D.GraphicsPath();
            path.AddRoundedRectangle(new Rectangle(0, 0, Width, Height), new Size(15, 15));
            var old = Region; Region = new Region(path); old?.Dispose();
        }
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Color.White); g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var border = new Pen(Color.FromArgb(211, 219, 235), 1.4f);
            g.DrawRoundedRectangle(border, new Rectangle(1, 1, Width - 3, Height - 3), new Size(14, 14));
        }
        protected override void OnPaint(PaintEventArgs e) { base.OnPaint(e); }
    }
    sealed class Choice : ToolStripMenuItem
    {
        readonly string title, tag;
        public Choice(string name, string size) : base(name + " " + size)
        {
            title = name; tag = size; AutoSize = false; Size = new Size(242, 46); Margin = Padding.Empty;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            if (title == AutoId) { PaintAuto(g, Width, Height, Checked, Selected || Pressed, false, ""); return; }
            var r = new Rectangle(1, 1, Width - 2, Height - 2);
            using var fill = new SolidBrush(Pressed ? Color.FromArgb(205, 224, 255) : Checked ? Color.FromArgb(228, 239, 255) : Selected ? Color.FromArgb(240, 244, 251) : Color.White);
            g.FillRoundedRectangle(fill, r, new Size(11, 11));
            if (Selected && Checked) { using var outline = new Pen(Color.FromArgb(155, 194, 255)); g.DrawRoundedRectangle(outline, r, new Size(11, 11)); }
            DrawBrand(g, title, 21, Height / 2, 24);
            using var face = F(16, true); using var small = F(13, true);
            var align = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
            int w = tag == "" ? 0 : Math.Min(60, TextRenderer.MeasureText(tag, small).Width + 10);
            TextRenderer.DrawText(g, title, face, new Rectangle(42, 0, Width - 78 - w, Height), ink, align);
            if (w > 0)
            {
                var badge = new Rectangle(Width - 31 - w, 12, w, 22);
                using var tint = new SolidBrush(Color.FromArgb(215, 228, 255));
                g.FillRoundedRectangle(tint, badge, new Size(8, 8)); TextRenderer.DrawText(g, tag, small, badge, Color.FromArgb(42, 84, 169), align | TextFormatFlags.HorizontalCenter);
            }
            if (Checked)
            {
                using var tick = new Pen(blue, 2.2f) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round, LineJoin = System.Drawing.Drawing2D.LineJoin.Round };
                g.DrawLines(tick, new Point[] { new(Width - 23, 23), new(Width - 19, 27), new(Width - 12, 19) });
            }
        }
    }
    ModelMenu modelsMenu = new();
    static string Pretty(string n) => n switch { "qwen3.5" => "Qwen 3.5", "llama3.1" => "Llama 3.1", "gemma4" => "Gemma 4", "qwen2.5-coder" => "Qwen 2.5 Coder", _ => n };
    void SyncPicker()
    {
        string raw = model.SelectedItem as string ?? "";
        picker.AutoMode = InAuto;
        var parts = raw.Split(':', 2);
        picker.Text = raw.Length == 0 ? "Няма модели" : Pretty(parts[0]);
        picker.TagText = parts.Length == 2 ? parts[1].ToUpperInvariant() : "";
        if (InAuto) picker.TagText = assignedName ?? "По задача";
        else if (raw.Length > 0 && !profiles.Any(p => p.Id == raw)) picker.TagText = "Липсва";
        picker.Enabled = model.Enabled && model.Items.Count > 0;
        picker.AccessibleName = "Избери модел • " + raw; tips.SetToolTip(picker, (OnLan?"LAN · "+api.BaseAddress+"\n":"")+(InAuto ? assignedName ?? "AUTO • Избор според задачата" : raw)); picker.Invalidate();
    }
    void InitPicker()
    {
        picker.SetBounds(0, 0, 252, 44);
        model.SelectedIndexChanged += (_, _) => SyncPicker(); model.EnabledChanged += (_, _) => SyncPicker();
        modelsMenu.Closed += (_, _) => { picker.Expanded = false; picker.Invalidate(); };
        picker.Click += (_, _) =>
        {
            modelsMenu.Items.Clear();
            foreach (string id in model.Items)
            {
                var parts = id.Split(':', 2);
                var item = new Choice(Pretty(parts[0]), id != AutoId && !profiles.Any(p => p.Id == id) ? "Липсва" : parts.Length > 1 ? parts[1].ToUpperInvariant() : "") { Checked = id == model.SelectedItem as string };
                item.Click += (_, _) =>
                {
                    model.SelectedItem = id;
                    if (id != AutoId) lastManual = id;
                    status.Text = InAuto ? "AUTO • Избор според задачата" : "Ръчен избор • " + id;
                    Remember(); input.Focus();
                }; modelsMenu.Items.Add(item);
            }
            modelsMenu.AutoSize = false; modelsMenu.Size = new Size(252, Math.Min(Screen.FromControl(picker).WorkingArea.Height - 80, 10 + modelsMenu.Items.Count * 46)); picker.Expanded = true; picker.Invalidate(); modelsMenu.Show(picker, 0, 48);
        };
        picker.KeyDown += (_, e) => { if (e.KeyCode == Keys.Down) { e.Handled = true; picker.PerformClick(); } };
        FormClosed += (_, _) => modelsMenu.Dispose();
    }
}
