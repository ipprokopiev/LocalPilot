using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

partial class Pilot
{
    static async Task<string> AskOnce(string name, List<object> messages, bool tools, CancellationToken ct, Action<string>? stream = null, JsonNode? schema = null, bool repair = false)
    {
        using var modelCall = Diagnostics.Request(name, stream != null, schema != null || tools);
        try
        {
            var body = new JsonObject { ["model"] = name, ["messages"] = System.Text.Json.JsonSerializer.SerializeToNode(messages), ["stream"] = stream != null, ["think"] = false };
            if (schema != null) body["format"] = schema;
            IncludeSkill(body, tools);
            if (repair) body["options"] = new JsonObject { ["temperature"] = 0.1, ["num_predict"] = schema?["properties"]?["cases"] == null ? 1200 : 520 };
            RecoveryScope.Current?.Configure(body);
            if (tools) body["format"] = JsonNode.Parse("""{"type":"object","properties":{"answer":{"type":"string"},"action":{"enum":["done","list","read","write","folder","notepad","calculator"]},"file":{"type":"string"},"content":{"type":"string"}},"required":["answer","action","file","content"]}""");
            if (stream != null)
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, "api/chat") { Content = JsonContent.Create(body) };
                using var response = await api.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
                await CheckOllama(response, ct);
                using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(ct));
                var buf = new System.Text.StringBuilder();
                while (await reader.ReadLineAsync(ct) is string line)
                {
                    var item = JsonNode.Parse(line)!;
                    if (item["error"] != null) throw new Exception(item["error"]!.ToString());
                    var chunk = item["message"]?["content"]?.ToString() ?? ""; modelCall?.Part(chunk.Length); buf.Append(chunk); stream(chunk);
                    if (item["done"]?.GetValue<bool>() == true)
                    {
                        await CountUsage(name, item);
                        if (repair && item["done_reason"]?.ToString() == "length") throw new InvalidDataException("Прекъсната поправка.");
                        modelCall?.Complete(); return buf.ToString();
                    }
                }
                throw new Exception("Прекъсната връзка");
            }
            using var res = await api.PostAsJsonAsync("api/chat", body, ct);
            await CheckOllama(res, ct);
            var j = JsonNode.Parse(await res.Content.ReadAsStringAsync(ct))!;
            await CountUsage(name, j);
            var content = j["message"]?["content"]?.ToString() ?? throw new Exception(j.ToString());
            modelCall?.Part(content.Length); modelCall?.Complete(); return content;
        }
        catch (Exception) when (ct.IsCancellationRequested) { Diagnostics.ModelCancelled(); throw new OperationCanceledException(ct); }
        catch (Exception e) { Diagnostics.Error("model.error", e); throw; }
    }

    Button web = Btn("Търси ↗");
}
