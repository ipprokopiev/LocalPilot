using System.Drawing.Drawing2D;

partial class Pilot {
    enum Notice { Cart, Built, Link, Search, Info, Error, Write, Replace, Access, Update }
    sealed class Sheet : Form {
        public Sheet() {
            AutoScaleMode=AutoScaleMode.None;
            Font=F(16);
            ForeColor=ink;
            BackColor=Color.White;
            DoubleBuffered=true;
            ShowInTaskbar=false;
            StartPosition=FormStartPosition.CenterParent;
            FormBorderStyle=FormBorderStyle.None;
            KeyPreview=true;
        }
        protected override CreateParams CreateParams {
            get { var p=base.CreateParams; p.ClassStyle |= 0x20000; return p; }
        }
        protected override void OnSizeChanged(EventArgs e) {
            base.OnSizeChanged(e);
            if(Width<60||Height<60)return;
            using var outline=new GraphicsPath();
            outline.AddRoundedRectangle(ClientRectangle,new Size(24,24));
            var previous=Region;
            Region=new Region(outline);
            previous?.Dispose();
        }
        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            using var border=new Pen(Color.FromArgb(213,219,229),1.5f);
            e.Graphics.DrawRoundedRectangle(border,new Rectangle(1,1,Width-3,Height-3),new Size(23,23));
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys key) {
            if(key==Keys.Escape){DialogResult=DialogResult.Cancel;return true;}
            return base.ProcessCmdKey(ref msg,key);
        }
    }

    sealed class Surface : Panel {
        public Color Tint=soft;
        public Surface(){DoubleBuffered=true;}
        protected override void OnPaint(PaintEventArgs e){
            var g=e.Graphics;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            using var brush=new SolidBrush(Tint);
            g.FillRoundedRectangle(brush,new Rectangle(0,0,Width-1,Height-1),new Size(16,16));
            base.OnPaint(e);
        }
    }

    Sheet DialogView(Notice kind,string title,string description,string action,string value="",string? preview=null,string[]? sites=null) {
        bool success=kind==Notice.Built;
        bool warning=kind==Notice.Error||kind==Notice.Replace;
        bool one=kind==Notice.Info||kind==Notice.Error;
        bool path=success||kind is Notice.Write or Notice.Replace or Notice.Access;
        var area=Screen.FromControl(this).WorkingArea;
        int w=Math.Min(preview!=null?750:570,area.Width-30);
        var d=new Sheet{Text=title,AccessibleName=title,Icon=Icon};
        var tooltip=new ToolTip{InitialDelay=250};
        d.Disposed+=(_,_)=>tooltip.Dispose();
        Color accent=warning?Color.FromArgb(196,49,49):success?Color.FromArgb(0,137,94):blue;
        var badge=new Panel{Location=new Point(28,26),Size=new Size(52,52),AccessibleName=title};
        badge.Paint+=(_,e)=>{
            var g=e.Graphics;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            using var wash=new SolidBrush(Color.FromArgb(25,accent));
            g.FillEllipse(wash,0,0,51,51);
            if(success){
                using var pen=new Pen(accent,3.8f){LineJoin=LineJoin.Round,StartCap=LineCap.Round,EndCap=LineCap.Round};
                g.DrawLines(pen,new Point[]{new(15,26),new(22,33),new(37,18)});
            }else{
                using var icon=new Font("Segoe MDL2 Assets",24,GraphicsUnit.Pixel);
                string mark=kind switch{Notice.Cart=>"\uE7BF",Notice.Search=>"\uE721",Notice.Link=>"\uE71B",Notice.Write=>"\uE74E",Notice.Access=>"\uE72E",Notice.Info=>"\uE946",_=>"\uE7BA"};
                TextRenderer.DrawText(g,mark,icon,badge.ClientRectangle,accent,TextFormatFlags.VerticalCenter|TextFormatFlags.HorizontalCenter);
            }
        };
        var close=Btn("×");close.SetBounds(w-54,18,36,36);close.Font=F(23);
        close.AccessibleName="Затвори";close.ForeColor=muted;close.DialogResult=DialogResult.Cancel;
        tooltip.SetToolTip(close,"Затвори (Esc)");
        d.Controls.AddRange([badge,close]);
        int y=93;
        void LabelRow(string text,Font face,Color color,int maxHeight,int space) {
            int height=TextRenderer.MeasureText(text,face,new Size(w-56,10000),TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix).Height+5;
            if(height>maxHeight){
                var detail=new RichTextBox{Text=text,ReadOnly=true,DetectUrls=false,BorderStyle=BorderStyle.None,ForeColor=color,BackColor=Color.White,Font=face,ScrollBars=RichTextBoxScrollBars.Vertical};
                detail.SetBounds(30,y,w-60,maxHeight);d.Controls.Add(detail);y+=maxHeight+space;
            }else{
                var label=new Label{Text=text,Font=face,ForeColor=color,UseMnemonic=false,AutoSize=false};
                label.SetBounds(26,y,w-52,height);d.Controls.Add(label);y+=height+space;
            }
        }
        LabelRow(title,F(25,true),ink,72,5);
        if(description.Length>0)LabelRow(description,F(16),muted,Math.Min(165,area.Height/4),17);
        if(value.Length>0){
            var card=new Surface{Tint=Color.FromArgb(244,246,250)};
            string caption=title=="План на тестовете"?"Тествана програма":sites!=null&&kind==Notice.Search?"Стъпки в браузъра":success||preview!=null?Path.GetFileName(value):kind switch{Notice.Cart=>"Продукт и количество",Notice.Search=>"Заявка към "+engine.Name,Notice.Link=>"Уеб адрес",_=>"Местоположение"};
            string shown=success?Path.GetDirectoryName(value)??value:value;
            var copy=Btn("\uE8C8");copy.Font=new Font("Segoe MDL2 Assets",18,GraphicsUnit.Pixel);copy.BackColor=card.Tint;copy.ForeColor=blue;
            copy.AccessibleName=path?"Копирай пълния път":"Копирай текста";
            tooltip.SetToolTip(copy,copy.AccessibleName);
            var heading=new Label{Text=caption,UseMnemonic=false,AutoEllipsis=true,Font=F(16,true),ForeColor=ink,BackColor=card.Tint};
            int left=success?66:16;
            int cw=w-56;
            copy.SetBounds(cw-53,13,39,39);
            heading.SetBounds(left-2,14,cw-left-60,24);
            var field=new RichTextBox{Text=shown,ReadOnly=true,BorderStyle=BorderStyle.None,BackColor=card.Tint,ForeColor=muted,DetectUrls=false,WordWrap=true,Font=F(14),ScrollBars=RichTextBoxScrollBars.Vertical,AccessibleName=caption};
            int fw=cw-left-63;
            int fh=Math.Clamp(TextRenderer.MeasureText(shown,field.Font,new Size(fw-14,1000),TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix).Height+8,26,92);
            field.ScrollBars=RichTextBoxScrollBars.None;
            field.SetBounds(left,40,fw,160);
            var extent=field.GetPositionFromCharIndex(Math.Max(0,field.TextLength-1)).Y+field.Font.Height+8;
            fh=Math.Clamp(Math.Max(fh,extent),26,kind==Notice.Cart?205:100);
            if(extent>fh)field.ScrollBars=RichTextBoxScrollBars.Vertical;
            field.Height=fh;
            card.SetBounds(28,y,cw,fh+53);
            card.Controls.AddRange([heading,field,copy]);
            if(success)card.Paint+=(_,e)=>{
                var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
                using var badgeFill=new SolidBrush(Color.FromArgb(220,233,255));
                g.FillRoundedRectangle(badgeFill,new Rectangle(15,16,39,43),new Size(10,10));
                using var symbol=new Font("Consolas",15,FontStyle.Bold,GraphicsUnit.Pixel);
                TextRenderer.DrawText(g,"EXE",symbol,new Rectangle(15,16,39,43),blue,TextFormatFlags.VerticalCenter|TextFormatFlags.HorizontalCenter);
            };
            copy.Click+=async(_,_)=>{
                try{Clipboard.SetText(value);copy.Text="\uE73E";copy.ForeColor=Color.SeaGreen;tooltip.Show("Копирано",copy,0,-28,1300);}
                catch(System.Runtime.InteropServices.ExternalException){tooltip.Show("Опитай отново",copy,0,-28,1300);}
                await Task.Delay(1500);if(!copy.IsDisposed){copy.Text="\uE8C8";copy.ForeColor=blue;}
            };
            d.Controls.Add(card);y+=card.Height+12;
        }
        if(preview!=null){
            var codePanel=new Surface{Tint=Color.FromArgb(27,33,46)};
            codePanel.SetBounds(28,y,w-56,Math.Clamp(area.Height-y-145,110,295));
            var codeView=new RichTextBox{Text=preview,BackColor=codePanel.Tint,ForeColor=Color.WhiteSmoke,ReadOnly=true,WordWrap=action=="Запази",DetectUrls=false,Font=new Font(action=="Запази"?"Segoe UI":"Consolas",15,GraphicsUnit.Pixel),BorderStyle=BorderStyle.None};
            codeView.SetBounds(14,14,codePanel.Width-28,codePanel.Height-28);codePanel.Controls.Add(codeView);
            d.Controls.Add(codePanel);y+=codePanel.Height+10;
        }
        y+=12;
        var yes=Btn(action);yes.DialogResult=DialogResult.OK;yes.BackColor=kind==Notice.Replace?Color.Firebrick:blue;yes.ForeColor=Color.White;
        int width=Math.Max(126,TextRenderer.MeasureText(action,yes.Font).Width+46);
        yes.SetBounds(w-28-width,y,width,45);
        var no=Btn(success?"Затвори":kind==Notice.Update?"По-късно":"Откажи");no.DialogResult=DialogResult.Cancel;no.SetBounds(yes.Left-135,y,123,45);
        no.Visible=!one;
        if(success){
            var launch=Btn("▶  Стартирай");
            launch.AccessibleName="Стартирай";
            launch.DialogResult=DialogResult.Yes;
            launch.BackColor=Color.FromArgb(0,122,103);
            launch.ForeColor=Color.White;
            tooltip.SetToolTip(launch,"Стартирай "+Path.GetFileName(value));
            if(w>=510){
                no.SetBounds(28,y,104,45);
                launch.SetBounds(w-177,y,149,45);
                yes.SetBounds(launch.Left-width-12,y,width,45);
            }else{
                no.SetBounds(28,y,(w-68)/2,45);
                yes.SetBounds(no.Right+12,y,w-40-no.Right,45);
                y+=54;
                launch.SetBounds(28,y,w-56,45);
            }
            d.Controls.Add(launch);
        }
        if(sites!=null)AddDuration(d,y,sites);
        d.Controls.AddRange([no,yes]);d.ClientSize=new Size(w,y+72);
        d.CancelButton=one?close:no;
        if(one||success)d.AcceptButton=yes;
        d.Shown+=(_,_)=>{if(one||success)yes.Focus();else no.Focus();};
        return d;
    }
    bool AskUser(Notice kind,string title,string description,string action,string value="",string? preview=null){
        using var d=DialogView(kind,title,description,action,value,preview);
        Diagnostics.Wait(true);
        try{return d.ShowDialog(this)==DialogResult.OK;}finally{Diagnostics.Wait(false);}
    }
    void Inform(string message,bool error=false)=>AskUser(error?Notice.Error:Notice.Info,error?"Действието не успя":"LocalPilot",message,"Разбрах");
    void BuiltProgram(string path){
        using var dialog=DialogView(Notice.Built,"Програмата е готова","Прегледай кода и отчета, преди да стартираш приложението.","Покажи в папката",path);
        var choice=dialog.ShowDialog(this);
        if(choice is DialogResult.OK or DialogResult.Yes)OpenBuild(path,choice==DialogResult.Yes);
    }
    static System.Diagnostics.ProcessStartInfo BuildCommand(string path,bool run){
        if(!Path.IsPathFullyQualified(path)||path.StartsWith(@"\\")||!path.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)||!File.Exists(path)||Linked(path))
            throw new IOException("Не намирам готовата програма на посочения локален път. Провери дали файлът е преместен или изтрит.");
        if(!run)return new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe")){
            ArgumentList={"/select,",path}
        };
        return new(path){WorkingDirectory=Path.GetDirectoryName(path)!,UseShellExecute=false};
    }
    void OpenBuild(string path,bool run){
        try{
            using var process=System.Diagnostics.Process.Start(BuildCommand(path,run));
            if(run&&process==null)throw new IOException("Windows не успя да стартира програмата.");
        }catch(Exception e){Inform(e.Message,true);}
    }
}



