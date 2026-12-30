using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

partial class Pilot{
    static class LanReports{
        internal record Settings(string Destination="",bool Auto=false,string Bind="");
        static string Config=>Path.Combine(root,"report-lan.json");
        internal static string Inbox=>Path.Combine(root,"LanInbox");
        const int Port=11436;
        static CancellationTokenSource? listener;
        static long next;
        static int sending;
        internal static string Status="";
        internal static Settings Read(){
            try{return JsonSerializer.Deserialize<Settings>(File.ReadAllText(Config))??new();}
            catch{return new();}
        }
        internal static IPAddress Parse(string address){
            if(!IPAddress.TryParse(address,out var ip)||!PrivateV4(ip.GetAddressBytes())||ip.ToString()!=address)
                throw BadChange("Въведи частен IPv4 адрес от LAN.");
            return ip;
        }
        internal static string[] Local()=>NetworkInterface.GetAllNetworkInterfaces().Where(n=>n.OperationalStatus==OperationalStatus.Up)
            .SelectMany(n=>n.GetIPProperties().UnicastAddresses).Select(u=>u.Address).Where(x=>PrivateV4(x.GetAddressBytes())).Select(x=>x.ToString()).Distinct().ToArray();
        internal static void Stop(){listener?.Cancel();listener=null;}
        internal static void Apply(Settings s){
            if(s.Auto||s.Destination!="")Parse(s.Destination);
            if(s.Bind!=""&&(!Support.Owner||!Local().Contains(s.Bind)))throw BadChange("За получаване избери собствен LAN адрес на компютъра с ключ.");
            Stop();
            if(s.Bind!=""){
                var server=new TcpListener(Parse(s.Bind),Port);
                server.Start(5);
                var life=listener=new();
                life.Token.Register(server.Stop);
                _=Task.Run(async()=>{
                    try{await Receive(server,life.Token);}
                    catch(Exception){if(!life.IsCancellationRequested)Status="Приемането спря.";}
                    finally{server.Stop();}
                });
            }
        }
        internal static void Start(){
            try{var s=Read();if(s.Bind!="")Apply(s);}catch{Status="Неуспешен старт на приемането. Провери LAN адреса.";}
        }
        internal static void Save(Settings s){
            var old=Read();
            try{Apply(s);Directory.CreateDirectory(root);LocalStore.Write(Config,s);}
            catch{Apply(old);throw;}
        }
        internal static async Task Receive(TcpListener server,CancellationToken ct,bool test=false){
            var recent=new Dictionary<IPAddress,long>();
            while(!ct.IsCancellationRequested){
                using var client=await server.AcceptTcpClientAsync(ct);
                try{
                    var ip=((IPEndPoint)client.Client.RemoteEndPoint!).Address;
                    if(!PrivateV4(ip.GetAddressBytes())&&!(test&&IPAddress.IsLoopback(ip)))continue;
                    if(recent.TryGetValue(ip,out long last)&&Environment.TickCount64-last<5000)continue;
                    if(recent.Count>1024)recent.Clear();
                    recent[ip]=Environment.TickCount64;
                    using var limit=CancellationTokenSource.CreateLinkedTokenSource(ct);limit.CancelAfter(5000);
                    var stream=client.GetStream();
                    byte[] size=new byte[4];
                    await stream.ReadExactlyAsync(size,limit.Token);
                    int length=System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(size);
                    if(length is <550 or >63000)continue;
                    byte[] data=new byte[length];
                    await stream.ReadExactlyAsync(data,limit.Token);
                    string body=Encoding.ASCII.GetString(data);
                    if(!Support.Open(body).StartsWith("LocalPilot ",StringComparison.Ordinal))continue;
                    Directory.CreateDirectory(Inbox);
                    var name=DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+ip+"-"+Guid.NewGuid().ToString("N")[..8]+".lpdiag";
                    LocalStore.Write(Path.Combine(Inbox,name),body);
                    foreach(var f in new DirectoryInfo(Inbox).GetFiles("*.lpdiag").Where(f=>System.Text.RegularExpressions.Regex.IsMatch(f.Name,@"^\d{8}-\d{6}-[\d.]+-[a-f0-9]{8}\.lpdiag$")).OrderByDescending(f=>f.Name).Skip(100))f.Delete();
                    await stream.WriteAsync("OK"u8.ToArray(),limit.Token);
                }catch(Exception)when(!ct.IsCancellationRequested){}
            }
        }
        internal static async Task Send(IPAddress ip,int port,string report){
            var data=Encoding.ASCII.GetBytes(Support.Prepare(report,false).Body);
            using var timeout=new CancellationTokenSource(10000);
            using var client=new TcpClient();
            await client.ConnectAsync(ip,port,timeout.Token);
            var stream=client.GetStream();
            byte[] size=new byte[4];
            System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(size,data.Length);
            await stream.WriteAsync(size,timeout.Token);await stream.WriteAsync(data,timeout.Token);
            byte[] ack=new byte[2];await stream.ReadExactlyAsync(ack,timeout.Token);
            if(Encoding.ASCII.GetString(ack)!="OK")throw new IOException();
        }
        internal static bool Trigger(string line)=>line.Contains(" ui.unresponsive ")||line.Contains(" ollama.400 ")||
            line.Contains(" ollama.500 ")||line.Contains(" task.timeout")||line.Contains(" model.error ")||line.EndsWith(" repair.duplicate count=3",StringComparison.Ordinal);
        internal static void Observe(string line){
            if(!Trigger(line)||Environment.TickCount64<Interlocked.Read(ref next)||Interlocked.Exchange(ref sending,1)!=0)return;
            _=Task.Run(async()=>{
                try{
                    var settings=Read();
                    if(!settings.Auto)return;
                    Interlocked.Exchange(ref next,Environment.TickCount64+900000);
                    var report=ReadReport();
                    if(report.Length==0)return;
                    await Send(Parse(settings.Destination),Port,report);
                    Status="Получено потвърждение · "+DateTime.Now.ToString("g");
                }catch{Status="Няма потвърждение от получателя.";}
                finally{Interlocked.Exchange(ref sending,0);}
            });
        }
        internal static Task Manual(string ip,string report)=>Send(Parse(ip),Port,report);
    }

    sealed partial class DiagnosticReport{
        void LanDialog(){
            using var panel=new Form{Text="Отчети в LAN",Icon=Icon,StartPosition=FormStartPosition.CenterParent,BackColor=Color.White,Font=F(15),ClientSize=new(722,580),AutoScroll=true};
            var s=LanReports.Read();
            void LabelAt(string text,int y,int h=35)=>panel.Controls.Add(new Label{Text=text,Bounds=new(24,y,674,h),ForeColor=ink});
            LabelAt("Изпращане без вход · IP на получателя",15);
            var ip=new TextBox{Text=s.Destination,Bounds=new(25,57,300,32)};
            var send=Btn("Изпрати сега");send.SetBounds(353,48,190,40);
            var auto=new CheckBox{Text="Автоматично при грешка или блокиране · до веднъж на 15 минути",Checked=s.Auto,Bounds=new(24,99,670,32)};
            LabelAt("Изпраща шифровано текущия диагностичен отчет до посочения LAN адрес. При дълъг лог се изпращат последните събития. Използвай доверена мрежа.",145,65);
            var bind=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Bounds=new(25,260,300,35)};
            var inbox=new ListBox{Bounds=new(24,310,670,141)};
            bind.Items.Add("Изключено");bind.Items.AddRange(LanReports.Local());bind.SelectedIndex=Math.Max(0,bind.Items.IndexOf(s.Bind));
            if(Support.Owner){
                LabelAt("Получаване · избери адрес на този компютър (TCP 11436)",216);
                panel.Controls.AddRange([bind,inbox]);
                if(Directory.Exists(LanReports.Inbox))inbox.Items.AddRange(Directory.GetFiles(LanReports.Inbox,"*.lpdiag").Select(f=>Path.GetFileName(f)!).OrderDescending().Take(100).ToArray());
                inbox.DoubleClick+=(_,_)=>{
                    if(inbox.SelectedItem is not string item)return;
                    try{
                        var data=File.ReadAllText(Path.Combine(LanReports.Inbox,item));
                        using var reader=new Form{Text=item,Size=new(880,620),StartPosition=FormStartPosition.CenterParent};
                        reader.Controls.Add(new TextBox{Dock=DockStyle.Fill,Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Both,WordWrap=false,Text=Support.Open(JsonSerializer.Deserialize<string>(data)!)});
                        reader.ShowDialog(panel);
                    }catch{MessageBox.Show(panel,"Отчетът не се отваря.");}
                };
                LabelAt("Двоен клик за преглед · до 100 отчета · часовете в UTC",451);
            }else panel.ClientSize=new(722,299);
            var save=Btn("Запази");save.SetBounds(530,panel.ClientSize.Height-68,160,43);save.BackColor=blue;save.ForeColor=Color.White;
            var status=new Label{Bounds=new(24,panel.ClientSize.Height-76,490,62),Text=LanReports.Status,ForeColor=muted};
            panel.Controls.AddRange([ip,auto,send,status,save]);
            send.Enabled=preview.TextLength>0;
            send.Click+=async(_,_)=>{
                send.Enabled=false;
                try{await LanReports.Manual(ip.Text.Trim(),preview.Text);status.Text="Получено потвърждение за отчета.";}
                catch{status.Text="Провери IP адреса, приемането и TCP 11436.";}
                finally{if(!panel.IsDisposed)send.Enabled=true;}
            };
            save.Click+=(_,_)=>{
                try{LanReports.Save(new(ip.Text.Trim(),auto.Checked,Support.Owner&&bind.SelectedIndex>0?bind.Text:""));panel.Close();}
                catch(Exception e){status.Text=e.Message;}
            };
            panel.ShowDialog(this);
        }
    }
}
