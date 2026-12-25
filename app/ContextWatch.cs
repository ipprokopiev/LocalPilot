partial class Pilot
{
    readonly System.Windows.Forms.Timer indexTimer = new() { Interval = 60000 };
    CancellationTokenSource? watchStop;
    void InitContext()
    {
        try { contextOptions = ReadOptions(); }
        catch (Exception e) { status.Text = "Не успях да заредя паметта. " + e.Message; }
        contextKey.Click += (_, _) => OpenContext();
        indexTimer.Tick += async (_, _) => await UpdateWatched();
        Shown += (_, _) => indexTimer.Start();
        FormClosing += (_, _) => watchStop?.Cancel();
        Disposed += (_, _) => indexTimer.Dispose();
    }
    static bool UnderFolder(string file, string folder) => file.StartsWith((Path.EndsInDirectorySeparator(folder) ? folder : folder + Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);
    static async Task<string> UpdateIndex(ContextOptions options, Profile? model, CancellationToken ct)
    {
        using var store = new KnowledgeStore();
        int updated = 0, errors = 0;
        var skip = options.Excluded.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var known = store.Files().ToDictionary(f => f.Path, StringComparer.OrdinalIgnoreCase);
        foreach (var folder in options.Folders)
        {
            ct.ThrowIfCancellationRequested();
            string[] paths;
            try { paths = KnowledgeFolder(folder, ct, true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { errors++; continue; }
            foreach (var path in paths)
            {
                ct.ThrowIfCancellationRequested();
                if (skip.Contains(path) || known.TryGetValue(path, out var prior) && prior.Current()) continue;
                try { if (await store.Index(path, ct)) updated++; }
                catch (Exception e) when (e is not OperationCanceledException) { errors++; }
            }
            var missing = known.Values.Where(f => UnderFolder(f.Path, folder) && !File.Exists(f.Path)).Select(f => f.Id).ToArray();
            if (missing.Length > 0) store.Remove(missing);
        }
        int count = model == null ? 0 : await store.FillVectors(model, 96, ct);
        return $"{DateTime.Now:HH:mm} · Обновени {updated} · Вектори {count} · Грешки {errors}";
    }
    async Task UpdateWatched()
    {
        if (watchStop != null || IsDisposed || active != null || scheduleStop != null || OwnedForms.Length != 0) return;
        var options = contextOptions;
        var model = OnLan ? null : VectorModel;
        if (options.Folders.Length == 0 && (!options.Automatic || model == null || !File.Exists(Path.Combine(root, "knowledge.db")))) return;
        using var stop = new CancellationTokenSource();
        watchStop = stop;
        try { watchStatus = await Task.Run(() => UpdateIndex(options, model, stop.Token)); }
        catch (OperationCanceledException) { }
        catch (Exception e) { watchStatus = "Неуспешна проверка · " + e.Message; }
        finally { watchStop = null; }
    }
}
