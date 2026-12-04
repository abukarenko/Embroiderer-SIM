using System.Globalization;
using System.Text;

namespace EmbroidererSim.Core;

public sealed record VectorContour(IReadOnlyList<PointMm> Points, string Layer, bool Closed, int? FillRgb = null, int? OutlineRgb = null, int? OutlineThread = null, double LineWidth = 0, double ZigzagDensity = 1.25);
public sealed record VectorArtwork(IReadOnlyList<VectorContour> Contours, IReadOnlyList<string> Warnings, string UnitsName, IReadOnlyList<EmbroideryRegion>? Regions = null, IReadOnlyDictionary<string, bool>? TrajectoryEnabled = null, IReadOnlyList<EmbroideryThread>? Threads = null, IReadOnlyDictionary<string,int>? TrajectoryThreads = null, IReadOnlyDictionary<string,double>? TrajectoryWidths = null, IReadOnlyDictionary<string,double>? TrajectoryDensities = null)
{
    public double MinX => Contours.SelectMany(c => c.Points).Min(p => p.X);
    public double MaxX => Contours.SelectMany(c => c.Points).Max(p => p.X);
    public double MinY => Contours.SelectMany(c => c.Points).Min(p => p.Y);
    public double MaxY => Contours.SelectMany(c => c.Points).Max(p => p.Y);
    public double Width => MaxX - MinX;
    public double Height => MaxY - MinY;
}

public enum ImportAnchor { Center, LowerLeft, DrawingOrigin }
public enum EmbroideryMode { Outline, Tatami }
public enum TatamiPattern { Brick, Diagonal, Herringbone, Irregular }
public sealed record ImportOptions(double Scale = 1, double Rotation = 0, double X = 0, double Y = 0,
    ImportAnchor Anchor = ImportAnchor.Center, bool MirrorX = false, double StitchLength = 2,
    double Feed = 2000, int Pwm = 740, bool TrimBetween = true, bool JoinEndpoints = true,
    EmbroideryMode Mode = EmbroideryMode.Outline, TatamiPattern Pattern = TatamiPattern.Brick,
    double RowSpacing = 0.4, double FillAngle = 45, double MinimumStitch = 0.5,
    bool Underlay = false, bool OutlineAfter = false, int Seed = 1);
public sealed record ImportResult(string Gcode, VectorArtwork Artwork, int StitchCount, int ContourCount);

public static class EmbroideryGenerator
{
    public static VectorArtwork Transform(VectorArtwork artwork, ImportOptions options)
    {
        if (artwork.Contours.Count == 0) throw new ArgumentException("В рисунке нет контуров");
        if (!double.IsFinite(options.Scale) || options.Scale <= 0 || options.Scale > 100000 ||
            !double.IsFinite(options.Rotation) || !double.IsFinite(options.X) || !double.IsFinite(options.Y))
            throw new ArgumentException("Проверьте масштаб и положение рисунка");
        var cx = artwork.MinX + artwork.Width / 2;
        var cy = artwork.MinY + artwork.Height / 2;
        var angle = options.Rotation * Math.PI / 180;
        var cos = Math.Cos(angle); var sin = Math.Sin(angle);
        PointMm Linear(PointMm p)
        {
            var x = (p.X - cx) * options.Scale * (options.MirrorX ? -1 : 1);
            var y = (p.Y - cy) * options.Scale;
            return new(x * cos - y * sin, x * sin + y * cos);
        }
        var relative = new VectorArtwork(artwork.Contours.Select(c => c with { Points = c.Points.Select(Linear).ToList() }).ToList(), artwork.Warnings, artwork.UnitsName, TrajectoryEnabled: artwork.TrajectoryEnabled, Threads: artwork.Threads, TrajectoryThreads: artwork.TrajectoryThreads, TrajectoryWidths: artwork.TrajectoryWidths, TrajectoryDensities: artwork.TrajectoryDensities);
        var origin = Linear(new(0, 0));
        var anchor = options.Anchor switch
        {
            ImportAnchor.LowerLeft => new PointMm(relative.MinX, relative.MinY),
            ImportAnchor.DrawingOrigin => origin,
            _ => new PointMm(relative.MinX + relative.Width / 2, relative.MinY + relative.Height / 2)
        };
        PointMm Move(PointMm p) { var q = Linear(p); return new(q.X - anchor.X + options.X, q.Y - anchor.Y + options.Y); }
        return relative with { Regions = artwork.Regions?.Select(r => r with { Rings = r.Rings.Select(c => c with { Points = c.Points.Select(Move).ToList() }).ToList() }).ToList(), Contours = relative.Contours.Select(c => c with
        {
            Points = c.Points.Select(p => new PointMm(p.X - anchor.X + options.X, p.Y - anchor.Y + options.Y)).ToList()
        }).ToList() };
    }

    // Endpoints within 0.01 mm are joined only inside the same DXF layer.
    // Spatial buckets avoid a quadratic scan of drawings containing many LINEs.
    public static IReadOnlyList<VectorContour> Join(IReadOnlyList<VectorContour> input, double tolerance = 0.01)
    {
        var result = new List<VectorContour>();
        var used = new bool[input.Count];
        var buckets = new Dictionary<(string Layer, long X, long Y), List<(int Index, bool Start)>>();
        (long X, long Y) Cell(PointMm p) => ((long)Math.Floor(p.X / tolerance), (long)Math.Floor(p.Y / tolerance));
        for (var i = 0; i < input.Count; i++)
        {
            if (input[i].Closed || input[i].Points.Count < 2) continue;
            foreach (var start in new[] { true, false })
            {
                var point = start ? input[i].Points[0] : input[i].Points[^1]; var cell = Cell(point);
                var key = (input[i].Layer, cell.X, cell.Y);
                if (!buckets.TryGetValue(key, out var items)) buckets[key] = items = [];
                items.Add((i, start));
            }
        }
        (int Index, bool Start)? Find(PointMm point, string layer)
        {
            var cell = Cell(point);
            (int Index, bool Start)? match = null;
            for (var dx = -1; dx <= 1; dx++) for (var dy = -1; dy <= 1; dy++)
                if (buckets.TryGetValue((layer, cell.X + dx, cell.Y + dy), out var items))
                    foreach (var item in items)
                        if (!used[item.Index] && point.DistanceTo(item.Start ? input[item.Index].Points[0] : input[item.Index].Points[^1]) <= tolerance &&
                            (match is null || item.Index < match.Value.Index)) match = item;
            return match;
        }
        for (var i = 0; i < input.Count; i++)
        {
            if (used[i]) continue;
            used[i] = true;
            var path = input[i];
            if (path.Closed) { result.Add(path); continue; }
            var points = path.Points.ToList();
            for (var side = 0; side < 2; side++)
            {
                if (side == 1) points.Reverse();
                while (points[0].DistanceTo(points[^1]) > tolerance && Find(points[^1], path.Layer) is { } next)
                {
                    used[next.Index] = true;
                    var extra = input[next.Index].Points;
                    points.AddRange((next.Start ? extra : extra.Reverse()).Skip(1));
                }
            }
            // Two passes reverse twice only if an initial pass was reversed;
            // restore original direction deterministically after joining heads.
            points.Reverse();
            var closed = points.Count > 2 && points[0].DistanceTo(points[^1]) <= tolerance;
            if (closed) points[^1] = points[0];
            result.Add(path with { Points = points, Closed = closed });
        }
        return result;
    }

    public static IReadOnlyList<PointMm> Resample(IReadOnlyList<PointMm> points, double maximum)
    {
        if (!double.IsFinite(maximum) || maximum < 0.1 || maximum > 20) throw new ArgumentException("Длина стежка должна быть от 0,1 до 20 мм");
        if (points.Count < 2) return points;
        var clean = new List<PointMm> { points[0] };
        foreach (var p in points.Skip(1)) if (clean[^1].DistanceTo(p) > 1e-9) clean.Add(p);
        var corners = new List<int> { 0 };
        for (var i = 1; i < clean.Count - 1; i++)
        {
            var a = clean[i - 1]; var b = clean[i]; var c = clean[i + 1];
            var dot = ((b.X - a.X) * (c.X - b.X) + (b.Y - a.Y) * (c.Y - b.Y)) / (a.DistanceTo(b) * b.DistanceTo(c));
            if (dot < Math.Cos(20 * Math.PI / 180)) corners.Add(i);
        }
        corners.Add(clean.Count - 1);
        var output = new List<PointMm> { clean[0] };
        for (var section = 1; section < corners.Count; section++)
        {
            var first = corners[section - 1]; var last = corners[section];
            var cumulative = new double[last - first + 1];
            for (var j = first + 1; j <= last; j++) cumulative[j - first] = cumulative[j - first - 1] + clean[j - 1].DistanceTo(clean[j]);
            var length = cumulative[^1];
            var countValue = Math.Ceiling(length / maximum);
            if (countValue > 500000 || output.Count + countValue > 500000) throw new ArgumentException("Больше 500 000 стежков: уменьшите размер или увеличьте длину стежка");
            var count = (int)countValue;
            var edge = 1;
            for (var n = 1; n <= count; n++)
            {
                var distance = length * n / count;
                while (edge < cumulative.Length - 1 && cumulative[edge] < distance) edge++;
                var a = clean[first + edge - 1]; var b = clean[first + edge];
                var fraction = (distance - cumulative[edge - 1]) / (cumulative[edge] - cumulative[edge - 1]);
                output.Add(new(a.X + (b.X - a.X) * fraction, a.Y + (b.Y - a.Y) * fraction));
            }
        }
        return output;
    }

    public static ImportResult Generate(VectorArtwork input, ImportOptions options)
    {
        if (!double.IsFinite(options.Feed) || options.Feed <= 0 || options.Feed > 100000 || options.Pwm is < 1 or > 1000)
            throw new ArgumentException("Проверьте подачу и PWM привода");
        var transformed = Transform(input, options);
        if (transformed.Contours.SelectMany(c => c.Points).Any(p => !double.IsFinite(p.X) || !double.IsFinite(p.Y) || Math.Abs(p.X) > 1e6 || Math.Abs(p.Y) > 1e6))
            throw new ArgumentException("Рисунок выходит за допустимый диапазон координат");
        if (transformed.Regions is not null) return RegionEmbroidery.Generate(transformed, options);
        var contours = options.JoinEndpoints ? Join(transformed.Contours) : transformed.Contours;
        if (options.Mode == EmbroideryMode.Tatami)
            return TatamiFill.Generate(transformed with { Contours = contours }, options);
        var source = new StringBuilder("(DXF contour embroidery)\nG21G90G94\nM100\nM5\n");
        var stitches = 0; var imported = 0;
        static PointMm Round(PointMm p) => new(Math.Round(p.X, 3), Math.Round(p.Y, 3));
        static string XY(PointMm p) => FormattableString.Invariant($"X{p.X:0.###}Y{p.Y:0.###}");
        foreach (var contour in contours)
        {
            var samples = (contour.LineWidth > 0 && !contour.Closed ? ZigzagLine.Generate(contour.Points, contour.LineWidth, options.StitchLength, contour.ZigzagDensity) : Resample(contour.Points, options.StitchLength)).Select(Round).ToList();
            var points = new List<PointMm>();
            foreach (var point in samples) if (points.Count == 0 || point != points[^1]) points.Add(point);
            if (points.Count < 2) continue;
            if (imported > 0 && options.TrimBetween) source.AppendLine("M8");
            source.AppendLine($"(Contour {++imported})");
            source.AppendLine("G0" + XY(points[0]));
            source.AppendLine("M3S" + options.Pwm.ToString(CultureInfo.InvariantCulture));
            source.AppendLine("G1F" + options.Feed.ToString("0.###", CultureInfo.InvariantCulture));
            foreach (var point in points.Skip(1))
            {
                source.AppendLine("G1" + XY(point));
                if (++stitches > 500000) throw new ArgumentException("Больше 500 000 стежков: уменьшите размер или увеличьте длину стежка");
            }
        }
        if (stitches == 0) throw new ArgumentException("После преобразования не осталось стежков");
        source.AppendLine("M30");
        return new(source.ToString(), transformed, stitches, imported);
    }
}
