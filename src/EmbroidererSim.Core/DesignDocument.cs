using System.Globalization;
using System.Text.RegularExpressions;

namespace EmbroidererSim.Core;

public readonly record struct PointMm(double X, double Y)
{
    public double DistanceTo(PointMm p) => Math.Sqrt(Math.Pow(X - p.X, 2) + Math.Pow(Y - p.Y, 2));
}

public sealed record StitchSegment(PointMm From, PointMm To, bool Jump, int Thread, int Line, string? PathId = null);

/// <summary>Editable design geometry and source are independent of firmware execution.
/// The parser provides a preview only; ARM firmware is the execution authority.
/// Future drawing/import tools can create geometry without depending on the UI.</summary>
public sealed class DesignDocument
{
    public IReadOnlyDictionary<int, int> ThreadNumbers { get; }
    public IReadOnlyDictionary<int, int> ThreadColors { get; }
    public string Source { get; }
    public IReadOnlyList<StitchSegment> Segments { get; }
    public IReadOnlyList<string> Warnings { get; }
    public string[] Lines { get; }
    public double MinX { get; }
    public double MaxX { get; }
    public double MinY { get; }
    public double MaxY { get; }
    public double Width => MaxX-MinX;
    public double Height => MaxY-MinY;
    public int Stitches { get; }
    public double ThreadLength { get; }

    private DesignDocument(string source, string[] lines, List<StitchSegment> segments, List<string> warnings, Dictionary<int,int> colors, Dictionary<int,int> numbers)
    {
        ThreadNumbers = numbers; ThreadColors = colors; Source = source; Lines = lines; Segments = segments; Warnings = warnings;
        if (segments.Count == 0) return;
        MinX = MaxX = segments[0].From.X; MinY = MaxY = segments[0].From.Y;
        foreach (var s in segments)
        {
            MinX = Math.Min(MinX,Math.Min(s.From.X,s.To.X)); MaxX = Math.Max(MaxX,Math.Max(s.From.X,s.To.X));
            MinY = Math.Min(MinY,Math.Min(s.From.Y,s.To.Y)); MaxY = Math.Max(MaxY,Math.Max(s.From.Y,s.To.Y));
            if (!s.Jump) { Stitches++; ThreadLength += s.From.DistanceTo(s.To); }
        }
    }

    public IEnumerable<StitchSegment> SegmentsOnLine(int line)
    {
        int lo = 0, hi = Segments.Count;
        while (lo < hi) { int mid = lo+(hi-lo)/2; if (Segments[mid].Line < line) lo = mid+1; else hi = mid; }
        for (int i=lo; i<Segments.Count && Segments[i].Line==line; i++) yield return Segments[i];
    }

    public StitchSegment? SegmentAtOrAfterLine(int line)
    {
        int lo = 0, hi = Segments.Count;
        while (lo < hi) { int mid = lo+(hi-lo)/2; if (Segments[mid].Line < line) lo = mid+1; else hi = mid; }
        return lo < Segments.Count ? Segments[lo] : null;
    }

    public static DesignDocument Parse(string source)
    {
        var numbers = new Dictionary<int,int>();
        var colors = new Dictionary<int,int>();
        var segments = new List<StitchSegment>();
        var warnings = new List<string>(); int omitted = 0;
        void Warn(string warning) { if (warnings.Count < 200) warnings.Add(warning); else omitted++; }
        var position = new PointMm(0, 0);
        var offset = new PointMm(0, 0);
        var absolute = true;
        double unit = 1;
        var motion = 1;
        var thread = 0;
        string? pathId = null;
        var lines = source.Replace("\r", "").Split('\n');
        for (var index = 0; index < lines.Length; index++)
        {
            var pathMatch = Regex.Match(lines[index], @"^\(PATH ([A-Z0-9:]+)\)$");
            if (pathMatch.Success) pathId = pathMatch.Groups[1].Value;
            var numberMatch = Regex.Match(lines[index], @"^\(NEEDLE (\d+)\)$");
            if (numberMatch.Success) numbers[thread] = int.Parse(numberMatch.Groups[1].Value, CultureInfo.InvariantCulture);
            var colorMatch = Regex.Match(lines[index], @"\(THREAD #([0-9A-Fa-f]{6})\)");
            if (colorMatch.Success) colors[thread] = int.Parse(colorMatch.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            var line = Regex.Replace(lines[index].Split(';')[0], @"\([^)]*\)", "").ToUpperInvariant();
            if (line.TrimStart().StartsWith('$')) continue;
            var words = Regex.Matches(line, @"([A-Z])\s*([+-]?(?:\d+(?:\.\d*)?|\.\d+))")
                .Select(m => (Letter: m.Groups[1].Value[0], Value: double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture))).ToList();
            var codes = words.Where(w => w.Letter == 'G').Select(w => w.Value).ToList();
            if (codes.Contains(20)) unit = 25.4;
            if (codes.Contains(21)) unit = 1;
            if (codes.Contains(90)) absolute = true;
            if (codes.Contains(91)) absolute = false;
            if (codes.Contains(0)) motion = 0;
            if (codes.Contains(1)) motion = 1;
            if (words.Any(w => w.Letter == 'M' && w.Value == 6)) thread++;
            var xs = words.Where(w => w.Letter == 'X').ToList();
            var ys = words.Where(w => w.Letter == 'Y').ToList();
            if (xs.Count == 0 && ys.Count == 0) continue;
            if (codes.Contains(92))
            {
                offset = new PointMm(xs.Count > 0 ? position.X - xs[^1].Value * unit : offset.X,
                                     ys.Count > 0 ? position.Y - ys[^1].Value * unit : offset.Y);
                continue;
            }
            if (codes.Any(g => g is not (0 or 1 or 20 or 21 or 90 or 91 or 94)))
            { Warn($"Строка {index + 1}: неподдерживаемая геометрия предпросмотра"); continue; }
            var target = new PointMm(xs.Count == 0 ? position.X : xs[^1].Value * unit + (absolute ? offset.X : position.X),
                                     ys.Count == 0 ? position.Y : ys[^1].Value * unit + (absolute ? offset.Y : position.Y));
            if (!double.IsFinite(target.X) || !double.IsFinite(target.Y) || Math.Abs(target.X) > 1e6 || Math.Abs(target.Y) > 1e6)
            { Warn($"Строка {index + 1}: координаты вне диапазона предпросмотра"); continue; }
            if (position.DistanceTo(target) > 0.00001) segments.Add(new(position, target, motion == 0, thread, index, pathId));
            position = target;
        }
        if (omitted > 0) warnings.Add($"Ещё предупреждений: {omitted}.");
        return new(source, lines, segments, warnings, colors, numbers);
    }
}
