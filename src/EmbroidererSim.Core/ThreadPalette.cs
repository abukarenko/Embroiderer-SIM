namespace EmbroidererSim.Core;

public sealed record EmbroideryThread(int Number, int Rgb);

public static class ThreadPalette
{
    public static int Color(VectorArtwork artwork, int? number) => artwork.Threads?.FirstOrDefault(t => t.Number == number)?.Rgb ?? 0x999999;

    // Legacy RGB drawings acquire numbers without changing their appearance.
    public static VectorArtwork Ensure(VectorArtwork artwork)
    {
        var threads = artwork.Threads?.ToList() ?? [];
        if (threads.Any(t => t.Number <= 0 || t.Rgb < 0 || t.Rgb > 0xffffff) || threads.Select(t => t.Number).Distinct().Count() != threads.Count)
            throw new ArgumentException("Номера нитей должны быть положительными и уникальными, цвета — RGB.");
        int? Assign(int? number, int rgb)
        {
            if (number is not null && threads.Any(t => t.Number == number)) return number.Value;
            var existing = threads.FirstOrDefault(t => t.Rgb == rgb);
            if (existing is not null) return existing.Number;
            if (artwork.Threads is not null)
                return threads.OrderBy(t => Distance(t.Rgb,rgb)).ThenBy(t => t.Number).FirstOrDefault()?.Number;
            int next = threads.Select(t => t.Number).DefaultIfEmpty(0).Max() + 1;
            threads.Add(new(next, rgb)); return next;
        }
        var regions = artwork.Regions?.Select(r =>
        {
            var fill = Assign(r.Style.FillThread,r.Style.FillRgb ?? RegionEmbroidery.DefaultFill);
            var outline = Assign(r.Style.OutlineThread,r.Style.OutlineRgb ?? RegionEmbroidery.DefaultOutline);
            return r with { Style = r.Style with { FillThread = fill, OutlineThread = outline,
                FillRgb = threads.FirstOrDefault(t => t.Number == fill)?.Rgb ?? r.Style.FillRgb,
                OutlineRgb = threads.FirstOrDefault(t => t.Number == outline)?.Rgb ?? r.Style.OutlineRgb } };
        }).ToList();
        var contours = artwork.Contours.Select(c => c.Closed ? c : c with { OutlineThread = Assign(c.OutlineThread, c.OutlineRgb ?? RegionEmbroidery.DefaultOutline) }).ToList();
        return artwork with { Regions = regions, Threads = threads, Contours = contours, TrajectoryThreads = artwork.TrajectoryThreads?.Where(p => threads.Any(t => t.Number == p.Value)).ToDictionary(p => p.Key,p => p.Value) };
    }

    public static int? Nearest(IReadOnlyList<EmbroideryThread> threads, int rgb) => threads.OrderBy(t => Distance(t.Rgb,rgb)).ThenBy(t => t.Number).FirstOrDefault()?.Number;

    private static int Distance(int a, int b) =>
        (int)(Math.Pow((a >> 16 & 255)-(b >> 16 & 255),2) + Math.Pow((a >> 8 & 255)-(b >> 8 & 255),2) + Math.Pow((a & 255)-(b & 255),2));

    // Two global stages guarantee that every contour is above every fill.
    // Sharing the last fill spool with the first outline group saves one change.
    public static IReadOnlyList<EmbroideryTrajectory> Schedule(IEnumerable<EmbroideryTrajectory> source)
    {
        var paths = source.Where(p => p.Enabled).ToArray();
        var fills = paths.Where(p => p.Fill).GroupBy(p => p.ThreadNumber).OrderBy(g => g.Key).ToList();
        var outlines = paths.Where(p => !p.Fill).GroupBy(p => p.ThreadNumber).OrderBy(g => g.Key).ToList();
        var common = fills.Select(g => g.Key).Intersect(outlines.Select(g => g.Key)).Order().Cast<int?>().FirstOrDefault();
        if (common is not null)
        {
            var last = fills.First(g => g.Key == common); fills.Remove(last); fills.Add(last);
            var first = outlines.First(g => g.Key == common); outlines.Remove(first); outlines.Insert(0, first);
        }
        return fills.Concat(outlines).SelectMany(g => g).ToArray();
    }
}
