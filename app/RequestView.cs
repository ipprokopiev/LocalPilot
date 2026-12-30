using System.Text;
using System.Text.Json.Nodes;

partial class Pilot {
    static readonly AsyncLocal<TraceBuffer?> jobTrace=new();
    sealed class TraceBuffer {
        readonly StringBuilder transcript=new();
        public void Add(string text){
            lock(transcript){
                if(transcript.Length>1900000)transcript.Remove(0,500000);
                transcript.Append(text);
            }
        }
        public string Read(){lock(transcript)return transcript.ToString();}
        public void Line(string text)=>Add($"\n\n[{DateTime.Now:HH:mm:ss}]  {text}\n");
        public void Request(JsonObject body){
            Line("ЗАЯВКА   →   "+body["model"]);
            if(body["messages"] is JsonArray messages)
                foreach(var m in messages)Add($"{m?["role"]}\n{m?["content"]}\n");
            if(body["format"]!=null)Add("Формат на отговора\n"+body["format"]+"\n");
            Line("ОТГОВОР   ←   "+body["model"]);
        }
    }
    sealed class RequestView:Form {
        readonly System.Windows.Forms.Timer clock=new(){Interval=220};
        public RequestView(Func<string> read,string title){
            Text="LocalPilot · "+title;
            StartPosition=FormStartPosition.CenterScreen;
            Size=new(980,710);MinimumSize=new(580,380);
            BackColor=Color.White;Padding=new(18);
            var view=new RichTextBox{Dock=DockStyle.Fill,ReadOnly=true,DetectUrls=false,BorderStyle=BorderStyle.None,Font=new Font("Consolas",11),BackColor=Color.FromArgb(22,31,45),ForeColor=Color.FromArgb(222,239,250),HideSelection=false};
            var panel=new Panel{Dock=DockStyle.Top,Height=54};
            var caption=new Label{Text=title,Font=F(17,true),ForeColor=ink,Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true};
            var follow=new CheckBox{Text="Следвай",Dock=DockStyle.Right,Width=110,Checked=true,Font=F(14)};
            var copy=Btn("Копирай");copy.Dock=DockStyle.Right;copy.Width=120;
            copy.Click+=(_,_)=>{try{if(view.TextLength>0)Clipboard.SetText(view.SelectionLength>0?view.SelectedText:view.Text);}catch{System.Media.SystemSounds.Beep.Play();}};
            panel.Controls.AddRange([caption,copy,follow]);Controls.AddRange([view,panel]);
            view.MouseWheel+=(_,e)=>{if(e.Delta>0)follow.Checked=false;};view.MouseDown+=(_,_)=>follow.Checked=false;
            string previous="";
            clock.Tick+=(_,_)=>{
                if(!follow.Checked)return;
                var text=read();
                if(text==previous)return;
                if(text.StartsWith(previous,StringComparison.Ordinal))view.AppendText(text[previous.Length..]);
                else view.Text=text;
                previous=text;view.Select(view.TextLength,0);view.ScrollToCaret();
            };
            follow.CheckedChanged+=(_,_)=>{if(follow.Checked){view.Select(view.TextLength,0);view.ScrollToCaret();}};
            FormClosed+=(_,_)=>clock.Dispose();clock.Start();
        }
    }
    TraceBuffer trace=new();
    void StartTrace(string task){
        trace=new();jobTrace.Value=trace;trace.Line("ЗАДАЧА");trace.Add(task);
    }
    void ShowRequests(){
        var view=new RequestView(()=>trace.Read(),"Заявки и отговори"){Icon=Icon};
        view.Show(this);
    }
}
