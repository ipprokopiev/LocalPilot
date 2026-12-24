using System.Diagnostics;
partial class Pilot {
    static readonly int[] Durations=[5,10,20,30];
    readonly System.Windows.Forms.Timer grantTimer=new(){Interval=500};
    readonly Button endGrant=Btn("Спри достъпа");
    HashSet<string> allowedSites=new(StringComparer.OrdinalIgnoreCase);
    long untilTick;
    bool usingGrant;
    static string Origin(string address)=>new Uri(address).GetLeftPart(UriPartial.Authority);
    bool grantMounted;
    void MountGrant(Panel d){
        endGrant.Visible=false;endGrant.Dock=DockStyle.Top;endGrant.Height=38;
        endGrant.BackColor=Color.FromArgb(239,234,255);endGrant.ForeColor=Color.FromArgb(97,48,188);
        if(!grantMounted){grantMounted=true;
            endGrant.Click+=(_,_)=>Revoke(true);
            grantTimer.Tick+=(_,_)=>RefreshGrant();
            FormClosed+=(_,_)=>grantTimer.Dispose();
        }
        d.Controls.Add(endGrant);
        endGrant.BringToFront();
        d.Controls.SetChildIndex(endGrant,4);if(untilTick>Environment.TickCount64)endGrant.Visible=true;
    }
    void Revoke(bool cancel){
        if(untilTick==0)return;
        untilTick=0;allowedSites.Clear();grantTimer.Stop();endGrant.Visible=false;
        if(cancel&&driving&&usingGrant)active?.Cancel();
        usingGrant=false;
    }
    void RefreshGrant(){
        long remaining=untilTick-Environment.TickCount64;
        if(remaining<=0){Revoke(true);return;}
        long seconds=(remaining+999)/1000;
        endGrant.Text=$"Достъп  {seconds/60:00}:{seconds%60:00}    ·    Спри достъпа";
    }
    void Grant(string[] sites,int minutes){
        if(!Durations.Contains(minutes)||sites.Length==0)return;
        allowedSites=new HashSet<string>(sites,StringComparer.OrdinalIgnoreCase);
        untilTick=Environment.TickCount64+minutes*60000L;
        tips.SetToolTip(endGrant,string.Join("\n",sites));
        RefreshGrant();endGrant.Visible=true;grantTimer.Start();
    }
    bool Authorized(string[] sites){
        if(untilTick==0||sites.Length==0)return false;
        if(Environment.TickCount64>=untilTick){Revoke(true);return false;}
        if(!sites.All(allowedSites.Contains))return false;
        usingGrant=true;return true;
    }
    sealed class TimeItem:ToolStripMenuItem{
        public TimeItem(int min):base(min+" минути"){AutoSize=false;Size=new Size(152,42);Margin=Padding.Empty;}
        protected override void OnPaint(PaintEventArgs e){
            var g=e.Graphics;g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var brush=new SolidBrush(Selected?Color.FromArgb(235,229,255):Color.White);
            g.FillRoundedRectangle(brush,new Rectangle(2,1,Width-4,Height-2),new Size(10,10));
            using var pen=new Pen(Color.FromArgb(115,72,206),1.6f);
            g.DrawEllipse(pen,13,13,16,16);g.DrawLines(pen,new Point[]{new(21,16),new(21,21),new(25,23)});
            using var font=F(15,true);
            TextRenderer.DrawText(g,Text,font,new Rectangle(39,0,110,Height),ink,TextFormatFlags.VerticalCenter);
        }
    }
    void AddDuration(Sheet dialog,int y,string[] sites){
        var time=Btn("Разреши за  ▾");time.Name="duration";time.ForeColor=Color.FromArgb(99,47,197);
        time.BackColor=Color.FromArgb(239,234,255);time.SetBounds(28,y,158,45);
        var menu=new ModelMenu{MinimumSize=new Size(158,0),AutoSize=false,Size=new Size(158,178)};
        foreach(var min in Durations){
            var option=new TimeItem(min);
            option.Click+=(_,_)=>{dialog.Tag=min;dialog.DialogResult=DialogResult.OK;};
            menu.Items.Add(option);
        }
        time.Tag=menu;
        time.Click+=(_,_)=>menu.Show(time,0,time.Height+3);
        dialog.Disposed+=(_,_)=>menu.Dispose();
        dialog.Controls.Add(time);
    }
    bool ConfirmBrowsing(string title,string details,string[] sites,bool plan){
        if(Authorized(sites))return true;
        var scope=string.Join(", ",sites);
        using var d=DialogView(plan?Notice.Search:Notice.Link,title,
            "Временният достъп важи за навигация и търсене в "+scope+". Бутоните и полетата изискват отделно разрешение.",
            plan?"Продължи":"Отвори",details,null,sites);
        if(d.ShowDialog(this)!=DialogResult.OK)return false;
        if(d.Tag is int duration){Grant(sites,duration);usingGrant=true;}
        return true;
    }
    bool ConfirmWebPlan(List<WebStep> steps){
        var sites=steps.Where(p=>p.Action is "open" or "search").Select(p=>p.Action=="search"?Origin((p.Provider??engine).Home):
            Origin(KnownAddress(p.Value)??throw new Exception("Провери адреса на сайта."))).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if(sites.Length==0)return true;
        string DescribeStep(WebStep p)=>p.Action switch{
            "open"=>"Отвори","read"=>"Прочети","search"=>"Търси с "+(p.Provider??engine).Name,"click"=>"Натисни","scroll"=>"Превърти","back"=>"Назад","forward"=>"Напред","list"=>"Покажи елементите","refresh"=>"Обнови",_=>p.Action};
        return ConfirmBrowsing("Да изпълня ли тези стъпки?",string.Join("\n",steps.Select((p,i)=>$"{i+1}. {DescribeStep(p)}  {p.Value}")),sites,true);
    }
    bool ConfirmWebLink(string address)=>ConfirmBrowsing("Да отворя ли връзката?",address,[Origin(address)],false);
}
