using System.Text.Json;
using EmbroidererSim.Core;

namespace EmbroidererSim;

internal static class ThreadCatalog
{
    public static IReadOnlyList<EmbroideryThread> Load(string path)
    {
        if (File.Exists(path))
        {
            try
            {
                var threads = JsonSerializer.Deserialize<List<EmbroideryThread>>(File.ReadAllText(path));
                if (threads is not null && threads.All(t => t is not null && t.Number > 0 && t.Rgb is >= 0 and <= 0xffffff) &&
                    threads.Select(t => t.Number).Distinct().Count() == threads.Count) return threads.OrderBy(t => t.Number).ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        }
        return [new(1,RegionEmbroidery.DefaultFill),new(2,RegionEmbroidery.DefaultOutline)];
    }

    public static void Save(string path, IReadOnlyList<EmbroideryThread> threads)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path,JsonSerializer.Serialize(threads,new JsonSerializerOptions { WriteIndented = true }));
    }
}
