using System.Diagnostics;

partial class Pilot {
    sealed partial class DiagnosticReport {
        readonly Button submit=Btn("Изпрати чрез GitHub");
        string? submitted;
        async Task SendReport(Control actions){
            var report=preview.Text;
            if(report.Length==0)return;
            actions.Enabled=false;
            bool attempted=false;
            string reference="";
            try{
                note.Text="Проверявам за активен профил в GitHub CLI…";
                string? login=await Support.Account();
                if(IsDisposed)return;
                bool web=login==null;
                var package=await Task.Run(()=>Support.Prepare(report,web));
                if(IsDisposed)return;
                reference=package.Title;
                var message=(web?"Ще се отвори попълнен формуляр в GitHub. Влез в профила си и потвърди с Create.":"Сигналът ще бъде публикуван от @"+login+".")+
                    "\n\nПолучател: ipprokopiev/LocalPilot · GitHub Issues\n\n"+
                    (package.Shortened?"Поради ограничението на размера ще се включат само последните събития. ":"")+
                    "Отчетът е шифрован за разработчика. Публични са профилът ти, заглавието, часът и шифрованият текст."+
                    (web?" Не променяй текста и не добавяй лични данни.":"")+
                    "\n\n"+(web?"Да отворя ли GitHub?":"Да изпратя ли отчета?");
                if(MessageBox.Show(this,message,"Изпращане на диагностика",MessageBoxButtons.YesNo,
                    MessageBoxIcon.Information,MessageBoxDefaultButton.Button2)!=DialogResult.Yes){
                    note.Text="Отказано. Отчетът не е изпратен.";return;
                }
                if(web){
                    Process.Start(new ProcessStartInfo(package.WebUrl){UseShellExecute=true});
                    note.Text="Потвърди в GitHub с Create. Ако текстът липсва, не изпращай празен сигнал. Използвай GitHub CLI или запази TXT.";
                    return;
                }
                attempted=true;note.Text="Изпращам шифрования отчет…";
                int id=await Support.Send(package);
                if(IsDisposed)return;
                submitted=report;
                note.Text=$"Изпратено успешно · GitHub #{id}. За нов отчет натисни „Обнови“.";
            }catch{
                if(!IsDisposed)note.Text=attempted?
                    "Не успях да потвърдя изпращането. Провери GitHub Issues за „"+reference+"“ преди повторен опит.":
                    "Не успях да подготвя сигнала. Можеш да запазиш отчета като TXT.";
            }finally{
                if(!IsDisposed){actions.Enabled=true;submit.Enabled=report!=submitted;}
            }
        }

        void ShowInbox(){
            using var window=new Form{Text="Получени отчети · GitHub",Icon=Icon,StartPosition=FormStartPosition.CenterParent,
                ClientSize=new Size(850,550),MinimumSize=new Size(640,350),Padding=new Padding(20),BackColor=Color.White,Font=F(15)};
            var top=new Panel{Dock=DockStyle.Top,Height=54};
            var list=new ComboBox{Dock=DockStyle.Fill,DropDownStyle=ComboBoxStyle.DropDownList,Font=F(16)};
            var refresh=Btn("Обнови");refresh.Dock=DockStyle.Right;refresh.Width=118;
            var open=Btn("Виж в GitHub");open.Dock=DockStyle.Right;open.Width=145;
            var box=new TextBox{ReadOnly=true,Multiline=true,WordWrap=false,Dock=DockStyle.Fill,ScrollBars=ScrollBars.Both,
                BackColor=soft,ForeColor=ink,Font=new Font("Consolas",10),BorderStyle=BorderStyle.None};
            var hint=new Label{Dock=DockStyle.Bottom,Height=42,TextAlign=ContentAlignment.MiddleLeft,ForeColor=muted,
                Text="Показани са сигналите сред последните 100 записи. Съдържанието е от външен подател."};
            top.Controls.AddRange([list,open,refresh]);
            window.Controls.AddRange([box,hint,top]);
            list.SelectedIndexChanged+=(_,_)=>{
                if(list.SelectedItem is not Support.Ticket item)return;
                try{box.Text=Support.Open(item.Body);box.SelectionStart=box.TextLength;box.ScrollToCaret();}
                catch{box.Text="Отчетът е променен, повреден или е шифрован с друг ключ.";}
            };
            open.Click+=(_,_)=>{
                string url=Support.Issues+(list.SelectedItem is Support.Ticket t?"/"+t.Id:"");
                try{Process.Start(new ProcessStartInfo(url){UseShellExecute=true});}
                catch{MessageBox.Show(window,url);}
            };
            async Task Reload(){
                refresh.Enabled=false;list.Items.Clear();box.Text="Зареждам сигналите от GitHub…";
                try{
                    var reports=await Support.Inbox();
                    if(window.IsDisposed)return;
                    foreach(var item in reports)list.Items.Add(item);
                    if(list.Items.Count==0)box.Text="Няма скорошни диагностични отчети.";
                    else list.SelectedIndex=0;
                }catch{if(!window.IsDisposed)box.Text="Не успях да заредя сигналите от GitHub. Провери връзката или опитай по-късно.";}
                finally{if(!window.IsDisposed)refresh.Enabled=true;}
            }
            refresh.Click+=async(_,_)=>await Reload();window.Shown+=async(_,_)=>await Reload();
            window.ShowDialog(this);
        }
    }
}
