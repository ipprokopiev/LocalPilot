using System.Text.Json;

internal static class LocalStore
{
    internal static void Write<T>(string path, T value)
    {
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(output, value);
                output.Flush(true);
            }
            File.Move(temp, path, true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }
    internal static List<T> ReadList<T>(string path, Func<T, bool> valid)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        using var reader = new StreamReader(stream);
        var items = JsonSerializer.Deserialize<List<T>>(reader.ReadToEnd());
        if (items == null || items.Any(t => t == null || !valid(t))) throw new InvalidDataException("Невалиден запис в историята.");
        return items;
    }
}

partial class Pilot
{
    static List<Turn> ReadChat(string path) => LocalStore.ReadList<Turn>(path, t => t.content != null && t.role is "user" or "assistant");
}
