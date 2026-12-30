using System.Diagnostics;
using System.Text;

partial class Pilot {
    protected override bool ProcessCmdKey(ref Message msg,Keys keyData){
        if(WorkspaceKey(keyData))return true;
        if(keyData!=Keys.F12)return base.ProcessCmdKey(ref msg,keyData);
        ShowReport();
        return true;
    }
    void ShowReport(){
        var existing=OwnedForms.OfType<DiagnosticReport>().FirstOrDefault();
        if(existing!=null){existing.Activate();return;}
        new DiagnosticReport().Show(this);
    }
    static string ReadReport(){
        var logs=Diagnostics.Files().Where(f=>f.LastWriteTimeUtc>=DateTime.UtcNow.AddDays(-7)&&f.Length<=Diagnostics.Limit+4096).Take(3).Reverse().ToArray();
        if(logs.Length==0)return "";
        var text=new StringBuilder("LocalPilot · диагностичен отчет · "+DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz")+"\r\n");
        text.AppendLine("Часовете в журнала са в UTC. ui.unresponsive означава, че интерфейсът не отговаря.");
        text.AppendLine("model.waiting означава чакане без нов текст. repair.duplicate означава повторена поправка.");
        foreach(var logFile in logs){
            using var file=new FileStream(logFile.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
            if(file.Length>Diagnostics.Limit+4096)continue;
            using var reader=new StreamReader(file,Encoding.UTF8);
            var contents=reader.ReadToEnd();
            if(contents.Length>0)text.AppendLine().AppendLine(contents.TrimEnd());
        }
        return text.ToString();
    }

    sealed partial class DiagnosticReport : Form {
        readonly TextBox preview=new(){Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Both,WordWrap=false,
            BorderStyle=BorderStyle.None,Font=new Font("Consolas",10),BackColor=soft,ForeColor=ink,Dock=DockStyle.Fill};
        readonly Label note=new(){Dock=DockStyle.Top,Height=54,ForeColor=muted,Font=F(15)};
        readonly Button save=Btn("Запази отчет…");
        public DiagnosticReport(){
            Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            Text="LocalPilot Диагностика";
            StartPosition=FormStartPosition.CenterScreen;
            ClientSize=new Size(810,540);MinimumSize=new Size(810,450);
            BackColor=Color.White;ForeColor=ink;Padding=new Padding(24);
            var heading=new Label{Text="Диагностика на LocalPilot",Font=F(24,true),Dock=DockStyle.Top,Height=46};
            var actions=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=60,Padding=new Padding(0,14,0,0),WrapContents=false,FlowDirection=FlowDirection.RightToLeft};
            var folder=Btn("Папка с логове");var refresh=Btn("Обнови");
            folder.Width=150;refresh.Width=100;save.Width=145;
            submit.BackColor=blue;submit.ForeColor=Color.White;submit.Width=210;
            var lan=Btn("LAN");lan.Width=68;lan.Click+=(_,_)=>LanDialog();
            actions.Controls.AddRange([submit,save,refresh,folder,lan]);
            submit.Click+=async(_,_)=>await SendReport(actions);
            var card=new Panel{Dock=DockStyle.Fill,BackColor=soft,Padding=new Padding(14)};
            card.Controls.Add(preview);
            Controls.AddRange([card,actions,note,heading]);
            if(Support.Owner){
                var inbox=Btn("Получени отчети");inbox.Dock=DockStyle.Right;
                var header=new Panel{Dock=DockStyle.Top,Height=50};
                heading.Dock=DockStyle.Fill;
                header.Controls.AddRange([heading,inbox]);Controls.Add(header);
                inbox.Click+=(_,_)=>ShowInbox();
            }
            refresh.Click+=(_,_)=>LoadReport();
            folder.Click+=(_,_)=>{
                try{
                    Directory.CreateDirectory(Diagnostics.Folder);
                    Process.Start(new ProcessStartInfo(Diagnostics.Folder){UseShellExecute=true});
                }catch(Exception e){MessageBox.Show(this,e.Message,Text);}
            };
            save.Click+=(_,_)=>{
                using var dialog=new SaveFileDialog{Title="Запази диагностичния отчет",FileName="LocalPilot-report-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".txt",
                    Filter="Текстов отчет (*.txt)|*.txt",DefaultExt="txt",AddExtension=true,OverwritePrompt=true};
                if(dialog.ShowDialog(this)!=DialogResult.OK)return;
                try{
                    File.WriteAllText(dialog.FileName,preview.Text,new UTF8Encoding(true));
                    note.Text="Отчетът е запазен. Прикачи TXT файла към съобщението си и опиши какво правеше, когато се появи проблемът.";
                }catch(Exception e){MessageBox.Show(this,e.Message,Text);}
            };
            Shown+=(_,_)=>LoadReport();
        }
        void LoadReport(){
            try{
                var report=ReadReport();
                save.Enabled=report.Length!=0;submit.Enabled=save.Enabled&&report!=submitted;
                note.Text=save.Enabled?"Прегледай последните събития и запази TXT файл за поддръжката. Отчетът не включва чатове, код или снимки. Нищо не се изпраща автоматично.":"Няма скорошни записи. Стартирай LocalPilot и натисни „Обнови“.";
                preview.Text=report;preview.SelectionStart=report.Length;preview.ScrollToCaret();
            }catch(Exception e){note.Text="Не успях да прочета журналите. "+e.Message;save.Enabled=submit.Enabled=false;preview.Clear();}
        }
    }
}
