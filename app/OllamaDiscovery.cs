using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

partial class Pilot {
    static bool PrivateV4(byte[] b)=>b.Length==4&&(b[0]==10||b[0]==192&&b[1]==168||
        b[0]==172&&b[1]>=16&&b[1]<=31);

    // Stay on the directly connected IPv4 LAN. Never expand a wide prefix beyond the local /24.
    static IEnumerable<Uri> LocalOllamaAddresses(IPAddress address,int prefix){
        var b=address.GetAddressBytes();
        if(!PrivateV4(b)||prefix is <1 or >30)yield break;
        int size=1<<(32-Math.Max(24,prefix));
        int first=b[3]/size*size;
        for(int i=first+1;i<first+size-1;i++){
            if(i==b[3])continue;
            yield return new Uri($"http://{b[0]}.{b[1]}.{b[2]}.{i}:11434/");
        }
    }
    static Uri[] NearbyOllama(){
        var targets=new HashSet<Uri>();
        foreach(var adapter in NetworkInterface.GetAllNetworkInterfaces()){
            if(adapter.OperationalStatus!=OperationalStatus.Up||
                adapter.NetworkInterfaceType is not (NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211))continue;
            if(adapter.Description.Contains("Virtual",StringComparison.OrdinalIgnoreCase))continue;
            foreach(var ip in adapter.GetIPProperties().UnicastAddresses){
                if(ip.Address.AddressFamily==AddressFamily.InterNetwork)
                    targets.UnionWith(LocalOllamaAddresses(ip.Address,ip.PrefixLength));
            }
        }
        return targets.ToArray();
    }
    static Task DiscoverOllama(Uri[] targets,Action<Uri,int> found,CancellationToken cancel)=>
        Parallel.ForEachAsync(targets,new ParallelOptions{MaxDegreeOfParallelism=12,CancellationToken=cancel},async (url,ct)=>{
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(1100);
            try{
                int count=await ProbeServer(url,timeout.Token);
                if(!ct.IsCancellationRequested)found(url,count);
            }catch(Exception e)when(e is HttpRequestException or OperationCanceledException or InvalidDataException
                or System.Text.Json.JsonException or InvalidOperationException or IOException or NotSupportedException){}
        });
}
