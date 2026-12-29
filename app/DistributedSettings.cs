partial class Pilot {
    void ShowNodes(Form owner){
        if(active!=null)return;
        List<TeamNode> nodes;
        try{nodes=ReadNodes();}catch(Exception e){Inform(e.Message,true);return;}
        using var d=new Sheet{Text="Разпределена работа",Icon=Icon,ClientSize=new(754,Math.Min(647,Screen.FromControl(owner).WorkingArea.Height-45)),AutoScroll=true};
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
        Caption("Разпределена работа",24,15,440,40,true);
        var board=KeyAt("Табло · Ctrl+Shift+R",454,14,219);
        board.Click+=(_,_)=>{d.DialogResult=DialogResult.Cancel;if(owner!=this)owner.DialogResult=DialogResult.Cancel;BeginInvoke((Action)ShowPool);};
        var close=KeyAt("×",685,14,40);close.DialogResult=DialogResult.Cancel;d.CancelButton=close;
        Caption("Запази модел от този компютър и поне един от LAN.",24,60,482,34);
        var home=KeyAt("Този компютър",541,55,183);
        Caption("Компютри · ● активен",24,104,300);
        var list=new ListBox{Bounds=new(24,136,331,213),IntegralHeight=false,Font=F(15),BackColor=soft,ForeColor=ink,BorderStyle=BorderStyle.None,HorizontalScrollbar=true};
        var add=KeyAt("＋ Нов",23,359,97);var remove=KeyAt("Премахни",126,359,110);var lead=KeyAt("Първи",243,359,112);
        Caption("Адрес на Ollama",377,104,320);
        var address=new ComboBox{Bounds=new(377,136,347,34),Font=F(15),AccessibleName="Адрес на Ollama"};
        var recent=ServerSettings();
        address.Items.AddRange(recent.Recent.Prepend(recent.Active).Prepend(HomeOllama).Concat(nodes.Select(n=>n.Address)).Distinct().ToArray());
        var search=KeyAt("Търси в LAN",377,180,158);
        var read=KeyAt("Зареди модели",541,180,183);
        Caption("Модел за този компютър",377,232,330);
        var models=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Bounds=new(377,263,347,34),Font=F(15),DropDownWidth=450,AccessibleName="Модел"};
        var enabled=new CheckBox{Text="Участва в задачите",Bounds=new(377,305,335,36),Font=F(16,true),ForeColor=Color.Teal};
        var saveNode=KeyAt("Запази компютъра",377,359,347);saveNode.ForeColor=Color.White;saveNode.BackColor=blue;
        d.Controls.AddRange([list,address,models,enabled]);
        var state=Caption("",24,405,699,54);
        var parallel=new CheckBox{Text="AUTO · паралелно програмиране, въпроси и проверки",Font=F(16,true),ForeColor=Color.Teal,Bounds=new(24,457,705,34),Checked=ParallelEnabled()};
        d.Controls.Add(parallel);
        parallel.Click+=(_,_)=>{
            try{Directory.CreateDirectory(root);LocalStore.Write(ParallelFile,parallel.Checked);
                state.Text=parallel.Checked?"Включено за AUTO. Изпращането към друг компютър изисква потвърждение.":"Автоматичното разпределяне е изключено. /team остава достъпно.";
            }catch(Exception e){parallel.Checked=ParallelEnabled();state.Text=e.Message;}
        };
        Caption("За ново приложение използвай /exe и описание. За отделни отговори постави по един въпрос на ред. За общ анализ използвай /team.",24,494,705,70);
        var use=KeyAt("Към чата",557,581,167);
        var count=Caption("",24,578,515,45);
        address.TextChanged+=(_,_)=>models.Items.Clear();
        void SelectNode(){
            var item=list.SelectedItem as TeamNode;
            address.Text=item?.Address??(nodes.Count==0?HomeOllama:"");models.Items.Clear();
            if(item!=null){models.Items.Add(item.Model);models.SelectedIndex=0;}
            enabled.Checked=item?.Enabled??true;
            remove.Enabled=item!=null;lead.Enabled=list.SelectedIndex>0;
            state.Text=item==null?"Избери адрес от списъка или въведи IP и порт. След това зареди моделите.":"Промени настройките или натисни „Нов“, за да добавиш друг компютър.";
        }
        void Draw(int index){
            list.Items.Clear();list.Items.AddRange(nodes.ToArray());list.SelectedIndex=index;SelectNode();
            int n=nodes.Count(x=>x.Enabled);
            bool local=nodes.Any(x=>x.Enabled&&OllamaAddress(x.Address).IsLoopback);
            count.Text="Активни · "+n+" от "+nodes.Count+(local?"  ·  с локален модел":"  ·  добави този компютър за AUTO");use.Enabled=n>=2;
        }
        void Store(List<TeamNode> next,int index){
            next=ValidateNodes(next);Directory.CreateDirectory(root);LocalStore.Write(NodeFile,next);nodes=next;Draw(index);
        }
        add.Click+=(_,_)=>{list.ClearSelected();SelectNode();address.Focus();};
        list.SelectedIndexChanged+=(_,_)=>SelectNode();
        saveNode.Click+=(_,_)=>{
            try{
                if(models.SelectedItem is not string selected)throw BadChange("Зареди моделите и избери един.");
                var node=new TeamNode(OllamaAddress(address.Text).AbsoluteUri,selected,enabled.Checked);
                var next=nodes.ToList();int index=list.SelectedIndex;
                if(index<0){index=next.Count;next.Add(node);}else next[index]=node;
                Store(next,index);state.Text="Запазено · "+node.Label();
            }catch(Exception e){state.Text=e.Message;}
        };
        lead.Click+=(_,_)=>{
            try{
                if(list.SelectedItem is not TeamNode selected)return;
                var next=nodes.ToList();next.RemoveAt(list.SelectedIndex);next.Insert(0,selected);Store(next,0);
            }catch(Exception e){state.Text=e.Message;}
        };
        remove.Click+=(_,_)=>{
            if(list.SelectedItem is not TeamNode selected)return;
            using var confirm=DialogView(Notice.Replace,"Да премахна ли компютъра?","Ще премахна само настройката за разпределена работа.","Премахни",selected.Label());
            if(confirm.ShowDialog(d)!=DialogResult.OK)return;
            try{var next=nodes.ToList();next.RemoveAt(list.SelectedIndex);Store(next,-1);}catch(Exception e){state.Text=e.Message;}
        };
        async Task Query(bool scan){
            Control[] fields=[home,parallel,list,address,models,enabled,add,remove,lead,saveNode,use,read,search];
            var prior=fields.Select(c=>c.Enabled).ToArray();
            foreach(var field in fields)field.Enabled=false;
            try{
                if(scan){
                    state.Text="Търся Ollama в локалната мрежа…";
                    var hosts=await Task.Run(NearbyOllama,token);
                    var hits=new System.Collections.Concurrent.ConcurrentBag<string>();
                    await DiscoverOllama(hosts,(uri,_)=>hits.Add(uri.AbsoluteUri),token);
                    token.ThrowIfCancellationRequested();
                    foreach(var url in hits.Order())if(!address.Items.Contains(url))address.Items.Add(url);
                    state.Text=hits.Count==0?"Не намерих сървъри. Можеш да въведеш адреса ръчно.":"Открити · "+hits.Count+". Избери от списъка с адреси.";
                }else{
                    state.Text="Зареждам моделите…";
                    string url=OllamaAddress(address.Text).AbsoluteUri;
                    string? selected=models.SelectedItem as string;
                    var names=await TeamModels(url,token);
                    token.ThrowIfCancellationRequested();
                    address.Text=url;models.Items.Clear();models.Items.AddRange(names);
                    if(names.Length>0)models.SelectedIndex=Math.Max(0,Array.IndexOf(names,selected));
                    state.Text=names.Length==0?"Не намерих локални модели.":"Избери текстов модел и натисни „Запази компютъра“.";
                }
            }catch(Exception e){if(!token.IsCancellationRequested)state.Text=TeamFailure(e);}
            finally{if(!token.IsCancellationRequested)for(int i=0;i<fields.Length;i++)fields[i].Enabled=prior[i];}
        }
        home.Click+=async(_,_)=>{
            int index=nodes.FindIndex(n=>n.Address==HomeOllama);
            list.SelectedIndex=index;SelectNode();address.Text=HomeOllama;
            await Query(false);
        };
        read.Click+=async(_,_)=>await Query(false);search.Click+=async(_,_)=>await Query(true);
        use.Click+=(_,_)=>{
            if(!input.Text.TrimStart().StartsWith("/team ",StringComparison.OrdinalIgnoreCase))input.Text="/team "+input.Text;
            input.SelectionStart=input.TextLength;d.DialogResult=DialogResult.OK;
            if(owner!=this)owner.DialogResult=DialogResult.Cancel;
        };
        Draw(nodes.Count==0?-1:0);d.ShowDialog(owner);
    }
}
