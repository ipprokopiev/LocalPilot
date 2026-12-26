using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

partial class Pilot
{
    void LayoutUI()
    {
        Text = "LocalPilot " + InstalledVersion.ToString(3); Font = F(16); BackColor = Color.White; ForeColor = ink; StartPosition = FormStartPosition.CenterScreen; var area = Screen.FromControl(this).WorkingArea; ClientSize = new(Math.Min(area.Width - 40, 1220), Math.Min(area.Height - 70, 820)); MinimumSize = new(920, 680); AutoScaleMode = AutoScaleMode.None;
        SetupCommands();
        strip.Dock = DockStyle.Left; strip.FlowDirection = FlowDirection.TopDown; strip.WrapContents = false;
        keysAttach = Btn("Прикачи файл"); removePhoto = Btn("Махни снимката");
        keysAttach.Click += (_, _) => InvokeAction("Прикачи файл");
        removePhoto.Click += (_, _) => InvokeAction("Махни снимката");
        reset.Text = "＋   Нов чат"; reset.BackColor = blue; reset.ForeColor = Color.White;
        resumeKey.Visible = false; resumeKey.ForeColor = Color.FromArgb(110, 62, 185);
        libraryKey.Click += (_, _) => InvokeAction("Моите проекти"); resumeKey.Click += async (_, _) => await ResumeEntry();
        folder.Text = "Избери проект"; save.Text = "Пази чата локално"; agent.Text = "Управление на PC";
        tips.SetToolTip(save, "Текстът се записва без криптиране. Последният чат се отваря при следващо стартиране.");
        tips.SetToolTip(agent, "Всяко действие с файлове и програми изисква потвърждение.");
        SideLayout();
        var main = new QuietPanel { Dock = DockStyle.Fill };
        var header = new QuietPanel { Dock = DockStyle.Top, Height = 58 }; WorkspaceHeader(header);
        var box = new QuietPanel { Dock = DockStyle.Bottom, Height = 142, Padding = new(18, 16, 18, 12) };
        var bar = new Panel { Dock = DockStyle.Bottom, Height = 44 };
        input.BackColor = Color.White; input.ForeColor = ink; input.Font = F(18); input.ScrollBars = ScrollBars.None; input.PlaceholderText = "Попитай LocalPilot…";
        keysAttach.Location = new Point(0, 2); removePhoto.Top = 2; keysAttach.Text = "＋  Прикачи"; keysAttach.Width = 122; removePhoto.Left = 130; removePhoto.Width = 145; removePhoto.Text = "Махни снимката"; removePhoto.Visible = false;
        status.TextChanged += (_, _) => removePhoto.Visible = photo != null;
        send.Dock = DockStyle.Right; send.Width = 118; send.BackColor = blue; send.ForeColor = Color.White;
        MountMonitor(); pilotWeb.SetBounds(132, 2, 116, 40); pilotWeb.ForeColor = blue;
        pilotWeb.Click += (_, _) => InvokeAction("Уеб агент");
        tips.SetToolTip(pilotWeb, "Управлявай сайта от чата • /web");
        skillsKey.SetBounds(258, 2, 102, 40); skillsKey.ForeColor = Color.FromArgb(99, 55, 180); skillsKey.BackColor = Color.FromArgb(241, 235, 255);
        skillsKey.Click += (_, _) => SkillMenu(); tips.SetToolTip(skillsKey, "Избери умение за следващото съобщение или добави ново.");
        scanButton.Width = 72; scanButton.Top = 2; scanButton.ForeColor = Color.Teal; scanButton.BackColor = Color.FromArgb(224, 246, 242);
        scanButton.Click += (_, _) =>
        {
            if (active != null) return;
            documentMenu.Items.Clear(); ScanCommands(documentMenu); documentMenu.Show(scanButton, 0, scanButton.Height);
        };
        tips.SetToolTip(scanButton, "Разпознай текст или запиши в Word");
        var canvasButton=Btn("◫  Canvas");
        canvasButton.SetBounds(0,2,100,40);
        canvasButton.ForeColor=Color.FromArgb(86,65,191);canvasButton.BackColor=Color.FromArgb(239,236,255);
        canvasButton.Click+=(_,_)=>OpenCanvas();
        tips.SetToolTip(canvasButton,"Текст и код с AI · Ctrl+Shift+E");
        void ShowWebKey()
        {
            watchCode.Width = bar.Width < 400 ? 126 : 134;
            int room = bar.Width - send.Width - (watchCode.Visible ? watchCode.Width : 0) - 8;
            if (photo != null && room < 160) { keysAttach.Visible = false; removePhoto.Left = 0; }
            else { keysAttach.Visible = true; removePhoto.Left = bar.Width < 535 ? 90 : 130; }
            pilotWeb.Visible = photo == null && room >= pilotWeb.Right;
            removePhoto.Width = Math.Max(65, Math.Min(bar.Width < 520 ? 94 : 145, room - removePhoto.Left));
            removePhoto.Text = removePhoto.Width < 140 ? "Махни" : "Махни снимката";
            scanButton.Left = removePhoto.Right + 8;
            scanButton.Visible = photo != null && room >= scanButton.Right;
            skillsKey.Left = photo == null ? pilotWeb.Right + 8 : scanButton.Right + 8;
            skillsKey.Visible = !watchCode.Visible && bar.Width >= skillsKey.Right + send.Width + 8;
            canvasButton.Left=skillsKey.Right+8;
            canvasButton.Visible=photo==null&&!watchCode.Visible&&room>=canvasButton.Right;
        }
        bar.SizeChanged += (_, _) => ShowWebKey();

        watchCode.VisibleChanged += (_, _) => ShowWebKey(); status.TextChanged += (_, _) => ShowWebKey();
        bar.Controls.AddRange([keysAttach, removePhoto, pilotWeb, scanButton, skillsKey, canvasButton, watchCode, send]); box.Controls.AddRange([input, thumbnail, bar]);
        InitDocuments(box);
        thumbnail.VisibleChanged += (_, _) => ShowWebKey();
        thumbnail.Disposed += (_, _) => thumbnail.Image?.Dispose();
        status.Font = F(13); status.ForeColor = muted; status.TextAlign = ContentAlignment.MiddleCenter;
        log.BackColor = Color.White; log.ForeColor = ink; log.Font = F(17);
        WelcomeLayout(); ComposerFrame(box);
        var footer = new QuietPanel { Dock = DockStyle.Bottom };
        WorkspaceFooter(footer);
        status.Height = 26; main.Controls.AddRange([monitorPane, welcome, chat, log, header, box, footer, status]);
        main.BackColor = Color.White; split.Panel1.Controls.Add(main); Controls.AddRange([split, strip]);
        void Compact()
        {
            int pad = Math.Max(main.Width < 680 ? 12 : 32, (main.Width - 960) / 2);
            main.Padding = new Padding(pad, 16, pad, 6);
            bool narrow = bar.Width < 535;
            pilotWeb.Left = narrow ? 91 : 132; pilotWeb.Width = narrow ? 102 : 116;
            send.Width = narrow ? 90 : 118; keysAttach.Width = narrow ? 87 : 122; keysAttach.Text = narrow ? "＋ Файл" : "＋  Прикачи";
            removePhoto.Left = narrow ? 90 : 130; ShowWebKey();
        }
        main.SizeChanged += (_, _) => Compact(); Compact();
        tips.SetToolTip(input, "Ctrl+V поставя документи, снимка или текст • Enter изпраща • Shift + Enter за нов ред • ↑ и ↓ за предишни съобщения");
    }
}
