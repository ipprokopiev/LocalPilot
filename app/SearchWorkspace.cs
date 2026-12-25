using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

partial class Pilot
{
    record Hit(string Title, string Link, string Summary, string? Citation = null)
    {
        public string Source => Citation ?? Link;
        public override string ToString() => new Uri(Link).Host + "   ·   " + Title;
    }
    static async Task<List<Hit>> BingFeed(string query, CancellationToken token)
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 1500000 };
        var bytes = await client.GetByteArrayAsync("https://www.bing.com/search?format=rss&q=" + Uri.EscapeDataString(query), token);
        using var reader = System.Xml.XmlReader.Create(new MemoryStream(bytes), new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Prohibit, XmlResolver = null });
        var doc = System.Xml.Linq.XDocument.Load(reader);
        return doc.Descendants("item").Select(x => new Hit(x.Element("title")?.Value ?? "", x.Element("link")?.Value ?? "", x.Element("description")?.Value ?? "")).Where(h => Uri.TryCreate(h.Link, UriKind.Absolute, out var u) && u.Scheme == "https" && u.UserInfo == "").DistinctBy(h => h.Link).Take(8).ToList();
    }
    void Browse(string url) { if (ActiveForm is Form dialog && dialog.Modal) dialog.Close(); OpenBrowser(url); }
    async Task FindWeb()
    {
        using var d = new Form { Icon = Icon, Text = "Търсене в интернет", StartPosition = FormStartPosition.CenterParent, ClientSize = new(790, 540), MinimumSize = new(790, 540), BackColor = Color.White, Font = F(16), Padding = new(20) };
        var hint = new Label { Dock = DockStyle.Top, Height = 42, Text = "Заявката ще бъде изпратена към " + engine.Name + ". Използвай кратки ключови думи." };
        var row = new Panel { Dock = DockStyle.Top, Height = 55 };
        var q = new TextBox { MaxLength = 500, PlaceholderText = "Какво търсиш?", Font = F(18), Width = 450, Top = 6 };
        var find = Btn("Търси"); find.SetBounds(464, 0, 110, 40); find.BackColor = blue; find.ForeColor = Color.White;
        var browser = Btn("В браузъра ↗"); browser.SetBounds(583, 0, 150, 40);
        row.Controls.AddRange([q, find, browser]);
        var list = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, HorizontalScrollbar = true, BorderStyle = BorderStyle.None, ForeColor = ink };
        var detail = new TextBox { Dock = DockStyle.Bottom, ReadOnly = true, Multiline = true, Height = 110, ScrollBars = ScrollBars.Vertical, BackColor = soft, BorderStyle = BorderStyle.None, Text = "Избери резултат за преглед. Моделът обобщава откъсите, предоставени от " + engine.Name + "." };
        var foot = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 56, Padding = new(0, 8, 0, 0) };
        var open = Btn("Отвори сайта ↗"); var sum = Btn("Обобщи в чата"); sum.BackColor = blue; sum.ForeColor = Color.White;
        open.Enabled = sum.Enabled = false; foot.Controls.AddRange([open, sum]); d.Controls.AddRange([list, detail, foot, row, hint]); d.AcceptButton = find;
        using var cancel = new CancellationTokenSource();
        d.FormClosing += (_, _) => cancel.Cancel();
        q.TextChanged += (_, _) => { list.Items.Clear(); open.Enabled = sum.Enabled = false; detail.Clear(); };
        list.SelectedIndexChanged += (_, _) => { if (list.SelectedItem is Hit h) { detail.Text = h.Source + "\r\n" + h.Summary; open.Enabled = true; } };
        open.Click += (_, _) => { if (list.SelectedItem is Hit h) try { Browse(h.Link); } catch (Exception e) { detail.Text = e.Message; } };
        browser.Click += (_, _) => { if (q.Text.Trim() != "") try { Browse(engine.Url(q.Text)); } catch (Exception e) { detail.Text = e.Message; } };
        find.Click += async (_, _) =>
        {
            if (q.Text.Trim() == "") { q.Focus(); return; }
            list.Items.Clear(); detail.Text = "Търся с " + engine.Name + "…"; q.Enabled = find.Enabled = open.Enabled = sum.Enabled = false;
            try
            {
                var hits = await Search(q.Text.Trim(), cancel.Token, d);
                if (cancel.IsCancellationRequested) return;
                list.Items.AddRange(hits.ToArray());
                if (hits.Count > 0) { list.SelectedIndex = 0; sum.Enabled = model.SelectedIndex >= 0; }
                else detail.Text = "Няма открити резултати. Опитай „В браузъра“.";
            }
            catch (Exception e) { if (!cancel.IsCancellationRequested) detail.Text = "Търсенето не успя. Опитай „В браузъра“. " + e.Message; }
            finally { if (!cancel.IsCancellationRequested) q.Enabled = find.Enabled = true; }
        };
        sum.Click += (_, _) => d.DialogResult = DialogResult.OK;
        d.Shown += (_, _) => q.Focus();
        if (d.ShowDialog(this) != DialogResult.OK) return;
        var sources = string.Join("\n\n", list.Items.Cast<Hit>().Take(5).Select((h, i) => $"[{i + 1}] {h.Title}\n{h.Source}\n{h.Summary}"));
        await Run(q.Text.Trim(), sources);
    }
}
