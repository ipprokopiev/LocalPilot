using System.Net;
using System.Net.Sockets;
static class LanChecks{
    [STAThread] static void Main(){
        ApplicationConfiguration.Initialize();
        Pilot.TestLan();
    }
}
partial class Pilot{
    static async ValueTask<Stream> LoopbackOnly(SocketsHttpConnectionContext context,CancellationToken ct){
        var host=context.DnsEndPoint;
        if(host.Host is not ("192.168.11.52" or "127.0.0.1")||host.Port!=11434)throw new IOException("Unexpected endpoint");
        var tcp=new TcpClient();
        try{await tcp.ConnectAsync(IPAddress.Loopback,11434,ct);return tcp.GetStream();}
        catch{tcp.Dispose();throw;}
    }
    internal static void TestLan(){
        void Check(bool ok,string label){
            if(!ok)throw new Exception(label);
            Console.WriteLine("PASS "+label);
        }
        root=Directory.CreateTempSubdirectory("LP-lan-").FullName;
        var lan=OllamaAddress("192.168.11.52");
        Check(lan.Port==11434&&OllamaAddress("localhost").AbsoluteUri==HomeOllama,"default port");
        Check(OllamaAddress("https://10.1.1.2:443/").Port==443&&OllamaAddress("[fd00::1]").Port==11434,"HTTPS and IPv6");
        foreach(string value in new[]{"8.8.8.8","172.32.0.1","https://name:pw@192.168.0.1","10.0.0.2/path","file:///tmp/x","0.0.0.0","10.1.1.2:0","example.org"}){
            try{OllamaAddress(value);throw new Exception("accepted "+value);}catch(InvalidDataException){}
        }
        Check(!LocalOllamaAddresses(IPAddress.Parse("8.8.8.8"),24).Any(),"reject non-LAN");
        var list=LocalOllamaAddresses(IPAddress.Parse("192.168.11.53"),29).ToArray();
        Check(list.Length==5&&list.Contains(lan)&&list.All(u=>u.Port==11434)&&!list.Any(u=>u.Host=="192.168.11.53"),"subnet and self exclusion");
        using var form=new Pilot();Exception? failure=null;
        form.Shown+=async(_,_)=>{
            try{
                await Task.Delay(1800);
                form.detect.Stop();form.resourceClock.Stop();
                while(form.scanning)await Task.Delay(100);
                var count=await ProbeServer(lan,default);
                Check(count>0,"real Ollama via simulated LAN: "+count);
                var localMap=form.mapFile;
                using var timer=new System.Windows.Forms.Timer{Interval=100};
                int ticks=0;
                timer.Tick+=(_,_)=>{
                    if(form.OwnedForms.FirstOrDefault() is not Sheet d)return;
                    if(++ticks>120){timer.Stop();d.Close();return;}
                    var row=d.Controls.OfType<FlowLayoutPanel>().Single().Controls.OfType<Button>().FirstOrDefault();
                    if(row==null)return;
                    timer.Stop();
                    using var shot=new Bitmap(d.Width,d.Height);
                    d.DrawToBitmap(shot,d.ClientRectangle);shot.Save(Path.Combine(AppContext.BaseDirectory,"lan.png"));
                    row.PerformClick();d.Controls.OfType<Button>().Single(b=>b.Text=="Свържи и запази").PerformClick();
                };
                timer.Start();
                Check(form.ServerDialog(form),"select discovered server");
                Check(OnLan&&form.profiles.Any(m=>m.Text)&&form.InAuto&&localMap!=form.mapFile&&form.Text.Contains(lan.Host),"models, AUTO and separate settings");
                api=homeClient;LoadServer();
                Check(api.BaseAddress==lan&&ServerSettings().Recent.Contains(lan.AbsoluteUri),"reload persisted choice");
                var id=Environment.GetEnvironmentVariable("LP_TEST_MODEL");
                if(id!=null){
                    using var timeout=new CancellationTokenSource(90000);
                    var answer=await Ask(id,[new{role="user",content="Reply only OK"}],false,timeout.Token);
                    Check(!string.IsNullOrWhiteSpace(answer),"real model reply "+Clip(answer,45));
                }
                await form.ActivateServer(new(HomeOllama),ServerSettings().Recent);
                if(id!=null){
                    using var target=OllamaHttp(lan);
                    using var watchdog=new CancellationTokenSource(150000);
                    var review=await CoverageQuery(id,"Формат .txt. Задача: напиши Здравей. Съдържание: Здравей",watchdog.Token,target);
                    Console.WriteLine("Review result "+review+" main="+api.BaseAddress+" local="+(api==homeClient));
                    Check(System.Text.Json.Nodes.JsonNode.Parse(review)?["missing"]?.AsArray().Count==0&&api==homeClient,"review on simulated LAN without switching main server");
                }
                Check(!OnLan&&form.mapFile==localMap&&api==homeClient&&ServerSettings().Active==HomeOllama,"back to local");
            }catch(Exception e){failure=e;}finally{form.Close();}
        };
        Application.Run(form);if(failure!=null)throw failure;
    }
}
