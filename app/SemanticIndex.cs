using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Runtime.InteropServices;

partial class Pilot
{
    static async Task CheckLocalModel(string id, string capability, CancellationToken ct)
    {
        using var check = await api.PostAsJsonAsync("api/show", new { model = id }, ct);
        check.EnsureSuccessStatusCode();
        var data = await check.Content.ReadFromJsonAsync<JsonObject>(ct);
        if (data == null || data["remote_host"] != null || data["remote_model"] != null ||
            id.Contains("cloud", StringComparison.OrdinalIgnoreCase) ||
            data["capabilities"]?.AsArray().Any(v => v?.ToString() == capability) != true)
            throw new InvalidDataException("Паметта изисква съвместим локален модел.");
    }
    sealed record VectorResponse(float[][] Embeddings);
    static async Task<float[][]> Embed(string id, string[] texts, CancellationToken ct)
    {
        CheckModel(api,id);
        using var resp = await api.PostAsJsonAsync("api/embed", new { model = id, input = texts, truncate = true }, ct);
        resp.EnsureSuccessStatusCode();
        var vectors = (await resp.Content.ReadFromJsonAsync<VectorResponse>(ct))?.Embeddings;
        if (vectors == null || vectors.Length != texts.Length) throw new InvalidDataException("Липсват вектори.");
        foreach (var v in vectors)
        {
            float norm = MathF.Sqrt(v.Sum(x => x * x));
            if (norm <= 0 || !float.IsFinite(norm)) throw new InvalidDataException("Невалиден вектор.");
            for (int i = 0; i < v.Length; i++) v[i] /= norm;
        }
        return vectors;
    }
    sealed partial class KnowledgeStore
    {
        static float Similarity(float[] q, byte[] buffer)
        {
            var v = MemoryMarshal.Cast<byte, float>(buffer.AsSpan());
            if (q.Length != v.Length) return -1;
            float dot = 0;
            for (int i = 0; i < q.Length; i++) dot += q[i] * v[i];
            return dot;
        }
        public async Task<int> FillVectors(Profile model, int limit, CancellationToken ct)
        {
            string key = model.Id + "@" + model.Digest;
            var valid = Files().Where(f => f.Current()).Select(f => f.Id).ToHashSet();
            if (valid.Count == 0) return 0;
            List<(long File, long Row, string Text)> missing = [];
            using (var cmd = Command("""
                SELECT file_id,s.rowid,body FROM snippets s
                WHERE NOT EXISTS(SELECT 1 FROM embeddings e WHERE e.source=s.file_id AND e.part=s.rowid AND e.model=$key)
                """))
            {
                cmd.Parameters.AddWithValue("$key", key);
                using var rows = cmd.ExecuteReader();
                while (missing.Count < limit && rows.Read())
                {
                    ct.ThrowIfCancellationRequested();
                    if (valid.Contains(rows.GetInt64(0))) missing.Add((rows.GetInt64(0), rows.GetInt64(1), rows.GetString(2)));
                }
            }
            if (missing.Count == 0) return 0;
            await CheckLocalModel(model.Id, "embedding", ct);
            foreach (var batch in missing.Chunk(12))
            {
                var values = await Embed(model.Id, batch.Select(p => p.Text).ToArray(), ct);
                using var tx = db.BeginTransaction();
                for (int n = 0; n < batch.Length; n++)
                {
                    ct.ThrowIfCancellationRequested();
                    using var cmd = Command("""
                        INSERT OR REPLACE INTO embeddings(model,source,part,vector)
                        SELECT $m,$f,$p,$v WHERE EXISTS(SELECT 1 FROM files WHERE id=$f)
                        """, tx);
                    cmd.Parameters.AddWithValue("$m", key);
                    cmd.Parameters.AddWithValue("$f", batch[n].File);
                    cmd.Parameters.AddWithValue("$p", batch[n].Row);
                    cmd.Parameters.AddWithValue("$v", MemoryMarshal.AsBytes(values[n].AsSpan()).ToArray());
                    cmd.ExecuteNonQuery();
                }
                tx.Commit();
            }
            return missing.Count;
        }
        public async Task<List<Evidence>> Nearest(Profile model, string query, CancellationToken ct)
        {
            var all = Files(); var files = all.Where(f => f.Current()).ToDictionary(f => f.Id);
            if (files.Count == 0) return [];
            var duplicates = all.GroupBy(f => Path.GetFileName(f.Path), StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            await CheckLocalModel(model.Id, "embedding", ct);
            var q = (await Embed(model.Id, [query], ct))[0];
            var best = new PriorityQueue<(long File, long Row), float>();
            using (var cmd = Command("SELECT source,part,vector FROM embeddings WHERE model=$m"))
            {
                cmd.Parameters.AddWithValue("$m", model.Id + "@" + model.Digest);
                using var rows = cmd.ExecuteReader();
                while (rows.Read())
                {
                    ct.ThrowIfCancellationRequested();
                    long id = rows.GetInt64(0);
                    if (!files.ContainsKey(id)) continue;
                    float score = Similarity(q, (byte[])rows[2]);
                    if (score < 0.49f) continue;
                    best.Enqueue((id, rows.GetInt64(1)), score);
                    if (best.Count > 6) best.Dequeue();
                }
            }
            List<Evidence> hits = [];
            while (best.TryDequeue(out var pair, out _))
            {
                using var cmd = Command("SELECT location,body FROM snippets WHERE rowid=$p AND file_id=$f");
                cmd.Parameters.AddWithValue("$p", pair.Row); cmd.Parameters.AddWithValue("$f", pair.File);
                using var row = cmd.ExecuteReader();
                if (!row.Read()) continue;
                string name = Path.GetFileName(files[pair.File].Path);
                if (duplicates.Contains(name)) name += " · №" + pair.File;
                hits.Insert(0, new(0, name, new(row.GetString(0), row.GetString(1))));
            }
            return hits;
        }
    }
    Profile? VectorModel => profiles.FirstOrDefault(p => p.Caps.Contains("embedding") && p.Id == contextOptions.VectorModel);
    async Task<(List<Evidence> Hits, int Stale, string Method)> Retrieve(string query, bool semantic, CancellationToken ct)
    {
        var model = semantic && !query.Trim().StartsWith('"') ? VectorModel : null;
        return await Task.Run(async () =>
        {
            using var store = new KnowledgeStore();
            var (exact, stale) = store.Search(query, ct);
            if (model == null) return (exact, stale, "по думи");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(35));
            try
            {
                var filled = OnLan ? 0 : await store.FillVectors(model, 48, timeout.Token);
                var semanticHits = await store.Nearest(model, query, timeout.Token);
                var combined = new List<Evidence>();
                var names = new Dictionary<string, int>();
                int budget = 10000;
                foreach (var e in exact.Take(2).Concat(semanticHits).Concat(exact))
                {
                    int cost = e.FileName.Length + e.Part.Text.Length + e.Part.Location.Length + 36;
                    if (cost > budget || combined.Any(h => h.FileName == e.FileName && h.Part == e.Part)) continue;
                    names.TryAdd(e.FileName, names.Count + 1);
                    combined.Add(e with { FileId = names[e.FileName] }); budget -= cost;
                    if (combined.Count >= 18) break;
                }
                return (combined, stale, "думи и смисъл · " + model.Id + (filled == 48 ? " · частичен индекс" : ""));
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                return (exact, stale, "по думи · семантичното търсене е недостъпно");
            }
        }, ct);
    }
}
