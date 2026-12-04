namespace EmbroidererSim.Core;

public sealed record EmbroideryTrajectory(string Id, int RegionId, bool Fill, string Name,
    IReadOnlyList<PointMm> Points, int Rgb, bool Enabled, int ThreadNumber = 0)
{
    public int Number { get; init; }
    public double LineWidth { get; init; }
    public double ZigzagDensity { get; init; } = 1.25;
}

public static class TrajectoryPlanner
{
    private readonly record struct Vertex(long X, long Y) : IComparable<Vertex>
    {
        public int CompareTo(Vertex other) { var x = X.CompareTo(other.X); return x != 0 ? x : Y.CompareTo(other.Y); }
    }
    private readonly record struct Edge(Vertex A, Vertex B);
    private static Edge Key(PointMm a, PointMm b)
    {
        var x = new Vertex((long)Math.Round(a.X * 1e6), (long)Math.Round(a.Y * 1e6));
        var y = new Vertex((long)Math.Round(b.X * 1e6), (long)Math.Round(b.Y * 1e6));
        return x.CompareTo(y) < 0 ? new(x, y) : new(y, x);
    }
    public static IReadOnlyList<EmbroideryTrajectory> Build(VectorArtwork artwork, ImportOptions options)
    {
        artwork = ThreadPalette.Ensure(artwork);
        var regions = artwork.Regions ?? [];
        var owners = new Dictionary<Edge, HashSet<int>>();
        foreach (var r in regions) foreach (var ring in r.Rings)
            for (int i = 1; i < ring.Points.Count; i++)
            {
                var key = Key(ring.Points[i - 1], ring.Points[i]);
                if (!owners.TryGetValue(key, out var set)) owners[key] = set = [];
                set.Add(r.Id);
            }
        bool Enabled(string id, bool fallback) => artwork.TrajectoryEnabled?.TryGetValue(id, out var value) == true ? value : fallback;
        var result = new List<EmbroideryTrajectory>();
        foreach (var region in regions)
        {
            string fillId = $"R{region.Id}:F";
            result.Add(new(fillId, region.Id, true, "Заливка", [], ThreadPalette.Color(artwork, region.Style.FillThread),
                Enabled(fillId, region.Style.Fill ?? options.Mode == EmbroideryMode.Tatami), region.Style.FillThread ?? 0));
            int part = 0;
            for (int ringIndex = 0; ringIndex < Math.Min(1,region.Rings.Count); ringIndex++)
            {
                var ring = region.Rings[ringIndex];
                var points = ring.Points;
                int n = points.Count - 1;
                if (n < 1) continue;
                string Owner(int i) => string.Join(',', owners[Key(points[i], points[i + 1])].Order());
                var groups = Enumerable.Range(0, n).Select(Owner).ToArray();
                // Start at an ownership change so a chain crossing vertex zero is not split in two.
                int start = Enumerable.Range(0, n).FirstOrDefault(i => groups[i] != groups[(i + n - 1) % n]);
                var chain = new List<PointMm> { points[start] };
                for (int step = 0; step < n; step++)
                {
                    int i = (start + step) % n;
                    chain.Add(points[i + 1]);
                    if (step != n - 1 && groups[i] == groups[(i + 1) % n]) continue;
                    string id = $"R{region.Id}:O{++part}";
                    int number = artwork.TrajectoryThreads?.TryGetValue(id,out var assigned) == true ? assigned : region.Style.OutlineThread ?? 0;
                    result.Add(new(id, region.Id, false, $"Обводка {part}", chain.ToArray(),
                        ThreadPalette.Color(artwork, number),
                        Enabled(id, region.Style.Outline ?? (options.Mode == EmbroideryMode.Outline || options.OutlineAfter)), number) { LineWidth = artwork.TrajectoryWidths?.GetValueOrDefault(id) ?? 0, ZigzagDensity = artwork.TrajectoryDensities?.GetValueOrDefault(id,1.25) ?? 1.25 });
                    chain = [points[(i + 1) % n]];
                }
            }
        }
        int openIndex = 0;
        foreach (var line in artwork.Contours.Where(c => !c.Closed))
        {
            string id = $"L{++openIndex}";
            result.Add(new(id, 0, false, $"Линия {openIndex}", line.Points, ThreadPalette.Color(artwork, line.OutlineThread), Enabled(id, true), line.OutlineThread ?? 0) { LineWidth = line.LineWidth, ZigzagDensity = line.ZigzagDensity });
        }
        return result.Select((path, index) => path with { Number = index + 1 }).ToArray();
    }

    public static VectorArtwork RemoveDuplicateOutlines(VectorArtwork artwork, ImportOptions options, out int removed)
    {
        var settings = artwork.TrajectoryEnabled?.ToDictionary(p => p.Key, p => p.Value) ?? [];
        var seen = new HashSet<Edge>(); removed = 0;
        foreach (var path in Build(artwork, options).Where(p => !p.Fill && p.RegionId > 0 && p.Enabled))
        {
            var edges = path.Points.Zip(path.Points.Skip(1), Key).Where(e => e.A != e.B).ToArray();
            if (edges.Length > 0 && edges.All(seen.Contains)) { settings[path.Id] = false; removed++; }
            else foreach (var edge in edges) seen.Add(edge);
        }
        return artwork with { TrajectoryEnabled = settings };
    }
}
