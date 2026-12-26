using System.Text.Json;

partial class Pilot {
    void ShowMcp(Form owner,string focusName=""){
        if(active!=null)return;
        List<McpHost> servers;
        try{servers=ReadMcp();}catch(Exception e){Inform(e.Message,true);return;}
        using var d=new Sheet{Text="MCP · външни инструменти",Icon=Icon,ClientSize=new(754,Math.Min(645,Screen.FromControl(owner).WorkingArea.Height-45)),AutoScroll=true};
        using var life=new CancellationTokenSource();
        var token=life.Token;
        d.FormClosing+=(_,_)=>life.Cancel();
        Label Caption(string text,int x,int y,int w,int h=25,bool title=false){
            var l=new Label{Text=text,UseMnemonic=false,Bounds=new(x,y,w,h),ForeColor=title?ink:muted,Font=F(title?23:14,title),TextAlign=ContentAlignment.MiddleLeft};
            d.Controls.Add(l);return l;
        }
        Button KeyAt(string label,int x,int y,int w){
            var b=Btn(label);b.SetBounds(x,y,w,40);d.Controls.Add(b);return b;
        }
        Caption("MCP · външни инструменти",24,13,530,43,true);
        var close=KeyAt("×",685,14,40);close.DialogResult=DialogResult.Cancel;d.CancelButton=close;
        Caption("Сървъри",24,67,180);
        var list=new ListBox{Bounds=new(24,96,201,383),IntegralHeight=false,Font=F(16),BackColor=soft,ForeColor=ink,BorderStyle=BorderStyle.None,HorizontalScrollbar=true};
        var add=KeyAt("＋ Нов",23,489,95);var remove=KeyAt("Изтрий",123,489,102);remove.ForeColor=Color.Firebrick;
        Caption("Име за чата",246,67,217);Caption("Връзка",486,67,215);
        var name=new TextBox{Bounds=new(246,96,225,32),MaxLength=36,Font=F(16),AccessibleName="Име на сървъра"};
        var type=new ComboBox{Bounds=new(486,96,238,32),Font=F(16),DropDownStyle=ComboBoxStyle.DropDownList,AccessibleName="Връзка"};
        type.Items.AddRange(["Streamable HTTP","Локална програма · stdio"]);
        var addressTitle=Caption("",246,132,454);
        var address=new TextBox{Bounds=new(246,159,478,32),MaxLength=2048,Font=F(15),AccessibleName="Адрес или програма"};
        var browse=KeyAt("…",674,153,50);
        var argsTitle=Caption("Аргументи · JSON масив от низове",246,195,478);
        var args=new TextBox{Bounds=new(246,222,478,53),Multiline=true,ScrollBars=ScrollBars.Vertical,MaxLength=12000,AccessibleName="Аргументи",Font=F(14)};
        var note=Caption("За локален сървър използвай http://127.0.0.1:порт/mcp. За отдалечен сървър използвай HTTPS. Поддържат се адреси без вход и без параметри в URL.",246,194,478,82);
        var enabled=new CheckBox{Text="Активен",Bounds=new(246,282,150,34),Font=F(16,true),ForeColor=Color.Teal};
        var check=KeyAt("Провери връзката",533,281,191);
        var output=new RichTextBox{Bounds=new(246,332,478,198),BackColor=soft,ForeColor=ink,Font=F(14),ReadOnly=true,DetectUrls=false,BorderStyle=BorderStyle.None};
        d.Controls.AddRange([list,name,type,address,args,enabled,output]);
        var state=Caption("",24,542,699,38);
        var use=KeyAt("Към чата",422,588,145);
        var saveHost=KeyAt("Запази",579,588,145);saveHost.BackColor=blue;saveHost.ForeColor=Color.White;
        Caption("Свързване само по твоя команда",24,590,365,36);
        void Mode(){
            bool local=type.SelectedIndex==1;
            browse.Visible=args.Visible=argsTitle.Visible=local;note.Visible=!local;
            address.Width=local?416:478;addressTitle.Text=local?"Път до доверен .exe файл":"Адрес на MCP сървъра";
            address.PlaceholderText=local?@"C:\...\server.exe":"http://127.0.0.1:3000/mcp";
        }
        void SelectHost(){
            var s=list.SelectedItem as McpHost??new("",false,"",[],true);
            name.Text=s.Name;type.SelectedIndex=s.Stdio?1:0;address.Text=s.Address;args.Text=JsonSerializer.Serialize(s.Args);
            enabled.Checked=s.Enabled;remove.Enabled=list.SelectedIndex>=0;
            Mode();state.Text="Настройките са локални. Не записвай пароли и токени в аргументите.";
            output.Text="Провери връзката, за да видиш инструментите.\n\n/mcp име\nСписък с инструменти\n\n/mcp име ? опиши задачата\nИзбор с Ollama и потвърждение\n\n/mcp име инструмент {}\nИзвикване с JSON аргументи";
        }
        void Draw(int index){
            list.Items.Clear();list.Items.AddRange(servers.ToArray());list.SelectedIndex=index;SelectHost();
        }
        McpHost Draft(){
            bool local=type.SelectedIndex==1;
            var parameters=local&&args.Text.Trim()!=""?JsonSerializer.Deserialize<string[]>(args.Text)??throw BadChange("Използвай JSON масив."):[];
            var s=new McpHost(name.Text.Trim(),local,address.Text.Trim(),parameters,enabled.Checked);
            CheckMcpHost(s);return s;
        }
        void Store(List<McpHost> next,int index){
            if(next.Count>32||next.Select(s=>s.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=next.Count)throw BadChange("Използвай различни имена и до 32 сървъра.");
            Directory.CreateDirectory(root);LocalStore.Write(McpPath,next);servers=next;Draw(index);
        }
        void Save(bool toChat){
            try{
                var s=Draft();int index=list.SelectedIndex;var next=servers.ToList();
                if(index<0){index=next.Count;next.Add(s);}else next[index]=s;
                Store(next,index);state.Text="Запазено · "+s.Name;
                if(toChat){
                    if(!s.Enabled){state.Text="Първо включи сървъра.";return;}
                    if(input.TextLength!=0&&!input.Text.Trim().Equals("/mcp",StringComparison.OrdinalIgnoreCase)){
                        state.Text="Текстът в чата е запазен. Въведи /mcp "+s.Name+" след него в ново съобщение.";return;
                    }
                    input.Text="/mcp "+s.Name+" ";input.SelectionStart=input.TextLength;d.DialogResult=DialogResult.OK;
                    if(owner!=this)owner.DialogResult=DialogResult.Cancel;
                }
            }catch(Exception e){state.Text=e.Message;}
        }
        add.Click+=(_,_)=>{list.ClearSelected();SelectHost();name.Focus();};
        list.SelectedIndexChanged+=(_,_)=>SelectHost();
        type.SelectedIndexChanged+=(_,_)=>Mode();
        saveHost.Click+=(_,_)=>Save(false);use.Click+=(_,_)=>Save(true);
        browse.Click+=(_,_)=>{using var f=new OpenFileDialog{Filter="Програма|*.exe"};if(f.ShowDialog(d)==DialogResult.OK)address.Text=f.FileName;};
        remove.Click+=(_,_)=>{
            if(list.SelectedIndex<0)return;
            using var confirm=DialogView(Notice.Replace,"Да премахна ли сървъра?","Ще изтрия само настройката в LocalPilot.","Премахни",servers[list.SelectedIndex].Name);
            if(confirm.ShowDialog(d)!=DialogResult.OK)return;
            try{var next=servers.ToList();next.RemoveAt(list.SelectedIndex);Store(next,-1);}catch(Exception e){state.Text=e.Message;}
        };
        check.Click+=async(_,_)=>{
            Control[] fields=[name,type,list,add,remove,args,address,enabled,browse,check,saveHost,use];
            try{
                if(Observing)throw BadChange("Проверката е изключена в режим „Наблюдение“.");
                var server=Draft();if(!ConfirmServer(server,d))return;
                foreach(var field in fields)field.Enabled=false;
                state.Text="Свързвам се…";output.Clear();
                using var limit=CancellationTokenSource.CreateLinkedTokenSource(token);limit.CancelAfter(25000);
                string text=await McpSession(server,(_,tools)=>Task.FromResult(McpCatalog(server.Name,tools)),limit.Token);
                if(!token.IsCancellationRequested){output.Text=text;state.Text="Проверката приключи. Натисни „Запази“, за да запазиш настройките.";}
            }catch(Exception e){if(!token.IsCancellationRequested){state.Text="Проверката не завърши.";output.Text=e.Message;}}
            finally{if(!token.IsCancellationRequested){foreach(var field in fields)field.Enabled=true;remove.Enabled=list.SelectedIndex>=0;}}
        };
        Draw(servers.Count==0?-1:Math.Max(0,servers.FindIndex(s=>s.Name==focusName)));d.ShowDialog(owner);
    }
}
