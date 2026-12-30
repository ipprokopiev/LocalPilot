using System.Net.Http.Json;
using System.Text.Json.Nodes;

partial class Pilot {
    sealed record InventorySource(Uri Address,Profile[] Models,bool Offline=false);
    static IEnumerable<Uri> InventoryPeers(Uri current,ServerPrefs settings,ModelAccess? restriction){
        return settings.Recent.Prepend(settings.Active).Prepend(HomeOllama)
            .Select(OllamaAddress).Distinct().Where(uri=>uri!=current&&
                (restriction==null||uri.AbsoluteUri==restriction.Server));
    }
    async Task<InventorySource> ReadInventory(Uri address,ModelAccess? restriction,CancellationToken ct){
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(7));
        using var client=OllamaHttp(address);
        client.MaxResponseContentBufferSize=4*1024*1024;
        try{
            var response=await client.GetFromJsonAsync<JsonObject>("api/tags",limit.Token);
            if(response?["models"] is not JsonArray tags)throw new InvalidDataException();
            var models=new List<Profile>();
            foreach(var tag in tags){
                if(tag?["name"]?.ToString() is not {Length:>0} name||!Allowed(restriction,address,name)
                    ||name.Contains("cloud",StringComparison.OrdinalIgnoreCase))continue;
                var profile=await InspectModel(tag,limit.Token,client);
                if(!profile.Caps.Contains("cloud"))models.Add(profile);
                if(ct.IsCancellationRequested)break;
            }
            return new(address,models.DistinctBy(p=>p.Id).ToArray());
        }catch(Exception e)when(e is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException or InvalidDataException or InvalidOperationException){
            return new(address,[],true);
        }
    }
}
