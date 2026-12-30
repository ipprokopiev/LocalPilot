partial class Pilot {
    const string WorkspaceSource="""
    sealed class Workspace : Form {
        static readonly Color Ink=Color.FromArgb(21,39,58), Muted=Color.FromArgb(83,103,124),
            Line=Color.FromArgb(220,228,235), Teal=Color.FromArgb(0,115,103), Mint=Color.FromArgb(228,247,241);
        static Font Face(float size,bool bold=false)=>new Font("Segoe UI",size,bold?FontStyle.Bold:FontStyle.Regular);
        readonly Values db;
        readonly string[] fields;
        readonly List<Button> actions=new();
        readonly List<Label> captions=new();
        readonly List<TextBox> inputs=new();
        readonly ListBox records=new(){BorderStyle=BorderStyle.None,DrawMode=DrawMode.OwnerDrawFixed,IntegralHeight=false};
        readonly Label result=new(){Text="-",TextAlign=ContentAlignment.MiddleRight,AutoEllipsis=true,AccessibleName="Резултат"};
        string note="Готово за работа";
        string current="";
        bool failure;
        int split,height,side,top,pad,leftWidth,columns;
        int D(int x)=>(int)Math.Round(x*DeviceDpi/96d);
        public Workspace(Values store,string title,string[] names){
            db=store;fields=names;Text=title;StartPosition=FormStartPosition.CenterScreen;
            AutoScaleMode=AutoScaleMode.None;DoubleBuffered=true;ResizeRedraw=true;AutoScroll=true;
            BackColor=Color.FromArgb(244,247,250);ForeColor=Ink;Font=Face(10.5f);
            for(int i=0;i<names.Length;i++){
                var caption=new Label{Text=names[i],UseMnemonic=false,BackColor=Color.White,AutoEllipsis=true,Font=Face(10,true)};
                var input=new TextBox{BorderStyle=BorderStyle.None,Font=Face(12),ForeColor=Ink,AccessibleName=names[i],TabIndex=i,MaxLength=150};
                input.GotFocus+=(_,_)=>Invalidate();input.LostFocus+=(_,_)=>Invalidate();
                input.TextChanged+=(_,_)=>{if(!updating)Status("-","Готово за работа",false);};
                inputs.Add(input);captions.Add(caption);Controls.Add(caption);Controls.Add(input);
            }
            records.AccessibleName="Записи";records.TabIndex=30;records.ForeColor=Ink;
            records.DrawItem+=PaintItem;
            records.SelectedIndexChanged+=(_,_)=>{
                if(records.SelectedItem is not Row row)return;
                updating=true;
                for(int i=0;i<row.Keys.Length;i++)inputs[i].Text=row.Keys[i];
                inputs[^1].Clear();updating=false;current=row.Id;
                Status(row.Amount.ToString(),"Избран запис",false);
            };
            result.Font=Face(16,true);Controls.Add(result);Controls.Add(records);
            Resize+=(_,_)=>Arrange();
            DpiChanged+=(_,_)=>Arrange();
            Scroll+=(_,_)=>Invalidate();
            Shown+=(_,_)=>{Arrange();inputs[0].Focus();};
            Status("-","Готово за работа",false);ReloadRows();
        }
        bool updating;
        public TextBox Field(int i)=>inputs[i];
        public Button ActionButton(string name,string op){
            int index=actions.Count;
            var button=new Button{Text=name,UseMnemonic=false,AccessibleName=name,TabIndex=inputs.Count+index,FlatStyle=FlatStyle.Flat,
                Font=Face(10,true),BackColor=Color.White,Cursor=Cursors.Hand};
            button.FlatAppearance.BorderSize=0;
            button.MouseEnter+=(_,_)=>button.Invalidate();button.MouseLeave+=(_,_)=>button.Invalidate();
            button.Paint+=(_,e)=>{
                bool hover=button.ClientRectangle.Contains(button.PointToClient(Cursor.Position));
                var fg=index==0?Color.White:Ink;
                var bg=index==0?(hover?Color.FromArgb(0,92,82):Teal):(hover?Mint:Color.FromArgb(239,244,248));
                var rect=button.ClientRectangle;
                e.Graphics.Clear(Color.White);
                Box(e.Graphics,rect,bg,bg,9);
                string symbol=op switch{"add"=>"+","subtract"=>"−","read"=>"⌕","multiply"=>"×","divide"=>"÷",_=>""};
                Draw(e.Graphics,(symbol==""?"":symbol+"  ")+name,rect,fg,10,true,TextFormatFlags.HorizontalCenter);
                if(button.Focused)ControlPaint.DrawFocusRectangle(e.Graphics,Rectangle.Inflate(rect,-5,-5),fg,bg);
            };
            Controls.Add(button);actions.Add(button);
            return button;
        }
        public void Start(){
            MinimumSize=new Size(D(380),D(390));
            var area=Screen.FromPoint(Cursor.Position).WorkingArea;
            ClientSize=new Size(Math.Min(D(928),area.Width-D(48)),Math.Min(D(520+Math.Max(0,inputs.Count-2)*86),area.Height-D(80)));
            Arrange();Application.Run(this);
        }
        void Arrange(){
            if(!IsHandleCreated||actions.Count==0||arranging)return;
            arranging=true;
            try{
                SuspendLayout();
                int w=ClientSize.Width;
                split=w>=D(790)?1:0;pad=D(w<D(500)?16:28);
                leftWidth=split==1?(w-2*pad-D(20))*49/100:w-2*pad;
                int inside=leftWidth-D(48);
                int maxWidth=actions.Max(b=>TextRenderer.MeasureText(b.Text,b.Font).Width)+D(39);
                columns=Math.Max(1,Math.Min(3,Math.Min(actions.Count, (inside+D(8))/(maxWidth+D(8)))));
                int buttonsY=D(174+inputs.Count*84);
                int statusY=buttonsY+D(54*((actions.Count+columns-1)/columns)+10);
                height=statusY+D(86);
                top=split==1?D(96):height+D(20);side=split==1?pad+leftWidth+D(20):pad;
                int bottom=Math.Max(ClientSize.Height-pad,split==1?height:top+D(300));
                AutoScrollMinSize=new Size(0,bottom+pad);
                var offset=AutoScrollPosition;
                void Place(Control c,int x,int y,int width,int h)=>c.SetBounds(x+offset.X,y+offset.Y,width,h);
                for(int i=0;i<inputs.Count;i++){
                    int y=D(158+i*84);
                    Place(captions[i],pad+D(24),y,inside,D(23));
                    Place(inputs[i],pad+D(38),y+D(37),inside-D(28),inputs[i].PreferredHeight);
                }
                int step=(inside+D(8))/columns;
                for(int i=0;i<actions.Count;i++)Place(actions[i],pad+D(24)+step*(i%columns),buttonsY+D(i/columns*54),step-D(8),D(44));
                Place(result,pad+leftWidth-D(155),statusY+D(7),D(114),D(46));
                records.ItemHeight=D(51);
                Place(records,side+D(16),top+D(111),w-pad-side-D(32),Math.Max(D(90),bottom-top-D(125)));
                records.Visible=records.Items.Count>0;
                Invalidate();
            }finally{ResumeLayout(false);arranging=false;}
        }
        bool arranging;
        sealed record Row(string Id,string[] Keys,int Amount){
            public override string ToString()=>string.Join(" · ",Keys)+"   "+Amount;
        }
        void ReloadRows(){
            records.BeginUpdate();
            try{
                records.Items.Clear();
                foreach(var (id,value) in db.ListValues()){
                    var keys=System.Text.Json.JsonSerializer.Deserialize<string[]>(id);
                    if(keys?.Length==inputs.Count-1)records.Items.Add(new Row(id,keys,value));
                }
                records.Visible=records.Items.Count>0;
            }finally{records.EndUpdate();}
        }
        public void Complete(string id,int value,string caption){
            current=id;ReloadRows();Status(value.ToString(),caption+" · резултат",false);
        }
        public void Invalid(string text)=>Status("ERROR",text,true);
        void Status(string value,string label,bool error){
            failure=error;note=label;result.Text=value;
            result.BackColor=error?Color.FromArgb(255,239,237):Mint;
            result.ForeColor=error?Color.Firebrick:Teal;
            if(value=="-"||error)current="";
            records.Invalidate();Invalidate();
        }
        static void Draw(Graphics g,string text,Rectangle rect,Color color,float size,bool bold=false,TextFormatFlags align=TextFormatFlags.Left){
            using var font=Face(size,bold);
            TextRenderer.DrawText(g,text,font,rect,color,align|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine|TextFormatFlags.NoPadding);
        }
        void Box(Graphics g,Rectangle r,Color fill,Color edge,int radius){
            int d=D(radius*2);r.Width--;r.Height--;
            using var p=new System.Drawing.Drawing2D.GraphicsPath();
            p.AddArc(r.Left,r.Top,d,d,180,90);p.AddArc(r.Right-d,r.Top,d,d,270,90);
            p.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);p.AddArc(r.Left,r.Bottom-d,d,d,90,90);p.CloseFigure();
            using var brush=new SolidBrush(fill);using var pen=new Pen(edge);
            g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;g.FillPath(brush,p);g.DrawPath(pen,p);
        }
        void PaintItem(object sender,DrawItemEventArgs e){
            if(e.Index<0||records.Items[e.Index] is not Row row)return;
            var g=e.Graphics;var r=e.Bounds;
            bool selected=row.Id==current;
            using var brush=new SolidBrush(selected?Mint:Color.White);g.FillRectangle(brush,r);
            Draw(g,string.Join(" · ",row.Keys),new Rectangle(D(10),r.Y,r.Width-D(135),r.Height),Ink,11,true);
            Draw(g,row.Amount.ToString(),new Rectangle(r.Right-D(126),r.Y,D(114),r.Height),selected?Teal:Ink,11,true,TextFormatFlags.Right);
            using var pen=new Pen(Line);g.DrawLine(pen,0,r.Bottom-1,r.Right,r.Bottom-1);
            if((e.State&DrawItemState.Focus)!=0)e.DrawFocusRectangle();
        }
        protected override void OnPaint(PaintEventArgs e){
            base.OnPaint(e);if(height==0)return;
            var g=e.Graphics;g.TranslateTransform(AutoScrollPosition.X,AutoScrollPosition.Y);
            int w=ClientSize.Width,rw=w-side-pad,bottom=AutoScrollMinSize.Height-pad;
            Box(g,new Rectangle(pad,D(24),D(48),D(48)),Teal,Teal,13);
            using var pen=new Pen(Color.White,D(2));
            Point P(int x,int y)=>new Point(pad+D(x),D(y));
            g.DrawPolygon(pen,new[]{P(24,35),P(36,41),P(36,54),P(24,61),P(12,54),P(12,41)});
            g.DrawLines(pen,new[]{P(12,41),P(24,48),P(36,41)});g.DrawLine(pen,P(24,48),P(24,61));g.DrawLine(pen,P(18,38),P(30,45));
            Draw(g,Text,new Rectangle(pad+D(64),D(21),w-2*pad-D(w>=D(560)?248:64),D(52)),Ink,20,true);
            if(w>=D(560)){
                Box(g,new Rectangle(w-pad-D(155),D(32),D(155),D(32)),Mint,Mint,15);
                using var dot=new SolidBrush(Teal);g.FillEllipse(dot,w-pad-D(140),D(44),D(8),D(8));
                Draw(g,"Локална база",new Rectangle(w-pad-D(121),D(32),D(115),D(32)),Teal,10,true);
            }
            Box(g,new Rectangle(pad,D(96),leftWidth,(split==1?bottom:height)-D(96)),Color.White,Line,16);
            Draw(g,"Операции",new Rectangle(pad+D(24),D(111),leftWidth-D(48),D(36)),Ink,14,true);
            for(int i=0;i<inputs.Count;i++)Box(g,new Rectangle(pad+D(24),D(184+i*84),leftWidth-D(48),D(44)),Color.White,inputs[i].Focused?Teal:Line,8);
            Box(g,new Rectangle(pad+D(24),height-D(86),leftWidth-D(48),D(60)),failure?Color.FromArgb(255,239,237):Mint,failure?Color.FromArgb(255,239,237):Mint,10);
            Draw(g,note,new Rectangle(pad+D(39),height-D(86),leftWidth-D(196),D(60)),failure?Color.Firebrick:Teal,10,true);
            Box(g,new Rectangle(side,top,rw,bottom-top),Color.White,Line,16);
            Draw(g,"Записи",new Rectangle(side+D(24),top+D(15),rw-D(112),D(36)),Ink,14,true);
            Draw(g,records.Items.Count.ToString(),new Rectangle(side+rw-D(84),top+D(15),D(60),D(36)),Teal,13,true,TextFormatFlags.Right);
            Box(g,new Rectangle(side+D(16),top+D(63),rw-D(32),D(40)),BackColor,BackColor,7);
            Draw(g,string.Join(" · ",fields[..^1]),new Rectangle(side+D(26),top+D(63),rw-D(175),D(40)),Muted,10,true);
            Draw(g,fields[^1],new Rectangle(side+rw-D(150),top+D(63),D(122),D(40)),Muted,10,true,TextFormatFlags.Right);
            if(records.Items.Count==0)Draw(g,"Все още няма записи",new Rectangle(side,top+D(110),rw,bottom-top-D(120)),Muted,11,false,TextFormatFlags.HorizontalCenter);
        }
    }
    """;
}
