using System.Net;
using System.Net.Sockets;
using System.Text.Json;

partial class Pilot {
    const int SensorPort=11435;
    sealed record Meter(int? Cpu,long Ram,long Free,int? Gpu,long Vram,long? Used){
        public static Meter From(LoadInfo l)=>new(l.Cpu,l.Total,l.Free,l.Primary?.Busy,l.Primary?.Total??0,l.Primary?.Used);
        public LoadInfo Decode(){
            if(Cpu is <0 or >100||Gpu is <0 or >100||Ram<0||Ram>1024*1024*GiB||Free<0||Free>Ram||
               Vram<0||Vram>1024*GiB||Used<0||Used>Vram)throw BadChange("Невалидни данни за ресурсите.");
            return new(Cpu,Ram,Free,Vram>0||Gpu!=null?[new("remote","GPU",Vram,Used,null,Gpu)]:[]);
        }
    }
    readonly Dictionary<string,(LoadInfo load,long at)> poolLoads=new();
    CancellationTokenSource? meterLife;
    string meterClient="";
    LoadInfo? PoolLoad(TeamNode node){
        var uri=OllamaAddress(node.Address);
        if(uri.IsLoopback)return capacity.Load;
        if(!PoolPrefs().Sensors)return null;
        return poolLoads.TryGetValue(uri.IdnHost,out var cached)&&Environment.TickCount64-cached.at<20000?cached.load:null;
    }
    static async Task<LoadInfo> FetchMeter(IPAddress host,int port,CancellationToken ct){
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(1200);
        using var socket=new TcpClient(host.AddressFamily);
        await socket.ConnectAsync(host,port,limit.Token);
        var bytes=new byte[512];int length=0;
        var stream=socket.GetStream();
        while(length<bytes.Length){
            int n=await stream.ReadAsync(bytes.AsMemory(length),limit.Token);
            if(n==0)break;
            length+=n;
        }
        if(length==0||length>=bytes.Length)throw BadChange("Липсва агент за ресурси.");
        return JsonSerializer.Deserialize<Meter>(bytes.AsSpan(0,length))!.Decode();
    }
    async Task RefreshPool(TeamNode[] nodes,CancellationToken ct){
        if(!PoolPrefs().Sensors)return;
        var hosts=nodes.Select(n=>OllamaAddress(n.Address)).Where(u=>!u.IsLoopback).Select(u=>u.IdnHost).Distinct();
        await Task.WhenAll(hosts.Select(async host=>{
            try{poolLoads[host]=(await FetchMeter(IPAddress.Parse(host),SensorPort,ct),Environment.TickCount64);}
            catch(Exception)when(!ct.IsCancellationRequested){poolLoads.Remove(host);}
        }));
        ct.ThrowIfCancellationRequested();
    }
    static async Task SendMeters(TcpListener server,IPAddress client,Func<LoadInfo> read,CancellationToken ct){
        try{
            while(!ct.IsCancellationRequested){
                using var socket=await server.AcceptTcpClientAsync(ct);
                if((socket.Client.RemoteEndPoint as IPEndPoint)?.Address.Equals(client)!=true)continue;
                try{await socket.GetStream().WriteAsync(JsonSerializer.SerializeToUtf8Bytes(Meter.From(read())),ct);}
                catch(IOException){}
                await Task.Delay(150,ct);
            }
        }finally{server.Stop();}
    }
    void StopMeter(){meterLife?.Cancel();meterLife=null;meterClient="";}
    void StartMeter(string address){
        if(!IPAddress.TryParse(address.Trim(),out var allowed)||allowed.AddressFamily!=AddressFamily.InterNetwork||
            !PrivateV4(allowed.GetAddressBytes())||IPAddress.IsLoopback(allowed))
            throw BadChange("Въведи частния IPv4 адрес на компютъра, който ще чете показателите.");
        var server=new TcpListener(IPAddress.Any,SensorPort);
        server.Start(4);
        var life=meterLife=new();
        meterClient=allowed.ToString();
        _=Serve();
        async Task Serve(){
            try{await SendMeters(server,allowed,()=>capacity.Load,life.Token);}
            catch(Exception e)when(life.IsCancellationRequested||e is SocketException){if(!life.IsCancellationRequested)Diagnostics.Error("team.meter",e);}
            finally{if(meterLife==life){meterLife=null;meterClient="";}life.Dispose();}
        }
    }
}
