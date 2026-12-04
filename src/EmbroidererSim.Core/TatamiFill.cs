namespace EmbroidererSim.Core;

/// <summary>Even-odd polygon fill. All lengths and topology are evaluated after the DXF transform.</summary>
public static class TatamiFill
{
    private const double Epsilon = 1e-8;
    private const int Limit = 500000;
    private sealed record Ring(List<PointMm> Points);
    private sealed class Geometry(List<Ring> rings)
    {
        public List<Ring> Rings { get; } = rings;
        private long work;
        public void Charge(long count)
        {
            work += count;
            if (work > 30000000) throw new ArgumentException("Заливка слишком сложная: увеличьте шаг рядов или упростите DXF");
        }
        public bool Contains(PointMm p)
        {
            Charge(Rings.Sum(r => r.Points.Count));
            var inside = false;
            foreach (var ring in Rings)
                for (var i = 0; i < ring.Points.Count; i++)
                {
                    var a = ring.Points[i]; var b = ring.Points[(i + 1) % ring.Points.Count];
                    if (OnSegment(p, a, b)) return true;
                    if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < a.X + (p.Y - a.Y) * (b.X - a.X) / (b.Y - a.Y)) inside = !inside;
                }
            return inside;
        }
        public bool InsideSegment(PointMm a, PointMm b)
        {
            var cuts = new List<double> { 0, 1 };
            var dx = b.X - a.X; var dy = b.Y - a.Y;
            Charge(Rings.Sum(r => r.Points.Count));
            foreach (var ring in Rings)
                for (var i = 0; i < ring.Points.Count; i++)
                {
                    var c = ring.Points[i]; var d = ring.Points[(i + 1) % ring.Points.Count];
                    var ex = d.X - c.X; var ey = d.Y - c.Y;
                    var denominator = dx * ey - dy * ex;
                    if (Math.Abs(denominator) < Epsilon) continue;
                    var t = ((c.X - a.X) * ey - (c.Y - a.Y) * ex) / denominator;
                    var u = ((c.X - a.X) * dy - (c.Y - a.Y) * dx) / denominator;
                    if (t > Epsilon && t < 1 - Epsilon && u >= -Epsilon && u <= 1 + Epsilon) cuts.Add(t);
                }
            cuts.Sort();
            for (var i = 1; i < cuts.Count; i++)
            {
                var t = (cuts[i - 1] + cuts[i]) / 2;
                if (!Contains(new(a.X + dx * t, a.Y + dy * t))) return false;
            }
            return true;
        }
        public List<PointMm>? Connect(PointMm a, PointMm b)
        {
            if (InsideSegment(a, b)) return [a, b];
            // Row endpoints lie on rings. Follow either arc of a shared ring rather than crossing a hole.
            foreach (var ring in Rings)
            {
                var count = ring.Points.Count;
                var ai = -1; var bi = -1;
                for (var i = 0; i < count; i++)
                {
                    if (OnSegment(a, ring.Points[i], ring.Points[(i + 1) % count])) ai = i;
                    if (OnSegment(b, ring.Points[i], ring.Points[(i + 1) % count])) bi = i;
                }
                if (ai < 0 || bi < 0) continue;
                List<PointMm> Arc(PointMm from, int first, PointMm to, int last)
                {
                    var result = new List<PointMm> { from };
                    if (first == last) { result.Add(to); return result; }
                    var i = (first + 1) % count;
                    for (var n = 0; n < count; n++, i = (i + 1) % count)
                    {
                        result.Add(ring.Points[i]);
                        if (i == last) break;
                    }
                    result.Add(to); return result;
                }
                var forward = Arc(a, ai, b, bi);
                var backward = Arc(b, bi, a, ai); backward.Reverse();
                var best = Length(forward) <= Length(backward) ? forward : backward;
                // A long boundary detour is replaced by an explicit jump, never by a stitched shortcut.
                return Length(best) <= Math.Max(10, 4 * a.DistanceTo(b)) ? best : null;
            }
            return null;
        }
    }

    private static double Cross(PointMm a, PointMm b, PointMm c) => (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
    private static bool OnSegment(PointMm p, PointMm a, PointMm b) =>
        Math.Abs(Cross(a, b, p)) <= Epsilon * Math.Max(1, a.DistanceTo(b)) &&
        p.X >= Math.Min(a.X, b.X) - Epsilon && p.X <= Math.Max(a.X, b.X) + Epsilon &&
        p.Y >= Math.Min(a.Y, b.Y) - Epsilon && p.Y <= Math.Max(a.Y, b.Y) + Epsilon;
    private static double Length(IReadOnlyList<PointMm> p) => p.Zip(p.Skip(1)).Sum(pair => pair.First.DistanceTo(pair.Second));
    private static bool Intersects(PointMm a, PointMm b, PointMm c, PointMm d)
    {
        if (Math.Max(a.X, b.X) < Math.Min(c.X, d.X) - Epsilon || Math.Max(c.X, d.X) < Math.Min(a.X, b.X) - Epsilon ||
            Math.Max(a.Y, b.Y) < Math.Min(c.Y, d.Y) - Epsilon || Math.Max(c.Y, d.Y) < Math.Min(a.Y, b.Y) - Epsilon) return false;
        var x = Cross(a, b, c); var y = Cross(a, b, d); var z = Cross(c, d, a); var w = Cross(c, d, b);
        return (x > Epsilon && y < -Epsilon || x < -Epsilon && y > Epsilon) &&
               (z > Epsilon && w < -Epsilon || z < -Epsilon && w > Epsilon) ||
               OnSegment(a, c, d) || OnSegment(b, c, d) || OnSegment(c, a, b) || OnSegment(d, a, b);
    }
    private static List<Ring> Validate(IReadOnlyList<VectorContour> contours)
    {
        var rings = new List<Ring>();
        foreach (var contour in contours.Where(c => c.Closed))
        {
            var points = new List<PointMm>();
            foreach (var p in contour.Points) if (points.Count == 0 || points[^1].DistanceTo(p) > Epsilon) points.Add(p);
            if (points.Count > 1 && points[0].DistanceTo(points[^1]) < Epsilon) points.RemoveAt(points.Count - 1);
            if (points.Count < 3) throw new ArgumentException("Замкнутый контур должен иметь хотя бы три разные точки");
            rings.Add(new(points));
        }
        if (rings.Count == 0) throw new ArgumentException("Для заливки нужен замкнутый контур. Включите соединение концов или замкните DXF");
        var edges = rings.SelectMany((r, ri) => r.Points.Select((a, i) => (Ring: ri, Index: i, A: a, B: r.Points[(i + 1) % r.Points.Count]))).ToList();
        if (edges.Count > 2500) throw new ArgumentException("Для заливки допускается до 2500 вершин: упростите кривые DXF");
        for (var i = 0; i < edges.Count; i++)
            for (var j = i + 1; j < edges.Count; j++)
            {
                var a = edges[i]; var b = edges[j];
                var adjacent = a.Ring == b.Ring && (b.Index == a.Index + 1 || a.Index == 0 && b.Index == rings[a.Ring].Points.Count - 1);
                if (adjacent)
                {
                    // Adjacent collinear edges may continue straight, but must not fold back over each other.
                    if (a.B == b.A && (OnSegment(b.B, a.A, a.B) || OnSegment(a.A, b.A, b.B)) ||
                        a.A == b.B && (OnSegment(b.A, a.A, a.B) || OnSegment(a.B, b.A, b.B)))
                        throw new ArgumentException("Контур содержит возврат по тому же ребру");
                    continue;
                }
                if (Intersects(a.A, a.B, b.A, b.B)) throw new ArgumentException("Контуры пересекаются или касаются. Разделите/объедините области в DXF перед заливкой");
            }
        foreach (var ring in rings)
            if (Math.Abs(ring.Points.Select((p, i) => p.X * ring.Points[(i + 1) % ring.Points.Count].Y - p.Y * ring.Points[(i + 1) % ring.Points.Count].X).Sum()) < Epsilon)
                throw new ArgumentException("Замкнутый контур имеет нулевую площадь");
        return rings;
    }

    private static List<PointMm> Row(double left, double right, double y, int row, ImportOptions options)
    {
        var maximum = options.StitchLength - 0.002; // Reserve for XY rounding in the emitted file.
        var phase = options.Pattern switch
        {
            TatamiPattern.Brick => (row % 2) * 0.5,
            TatamiPattern.Diagonal => (row % 4) * 0.25,
            TatamiPattern.Herringbone => new[] { 0d, .25, .5, .75, .5, .25 }[row % 6],
            _ => ((uint)unchecked(row * 1664525 + options.Seed * 1013904223) % 1000003) / 1000003d
        };
        var points = new List<PointMm> { new(left, y) };
        var first = (Math.Floor(left / maximum - phase) + 1 + phase) * maximum;
        if ((right - left) / maximum > Limit) throw new ArgumentException("Слишком много стежков в ряду");
        for (var x = first; x < right - Epsilon; x += maximum) points.Add(new(x, y));
        points.Add(new(right, y));
        // Keep the phase grid inside the row: redistributing the entire row erased the pattern.
        // Only move an edge penetration when there is space; unavoidable short stitches stay visible.
        var minimum = Math.Min(options.MinimumStitch, maximum);
        if (points.Count > 2)
        {
            if (points[1].X-left < minimum && left+minimum < points[2].X-Epsilon)
                points[1] = new(left+minimum,y);
            if (right-points[^2].X < minimum && right-minimum > points[^3].X+Epsilon)
                points[^2] = new(right-minimum,y);
        }
        return points;
    }

    public static ImportResult Generate(VectorArtwork artwork, ImportOptions options)
    {
        if (!double.IsFinite(options.RowSpacing) || options.RowSpacing < .1 || options.RowSpacing > 10 ||
            !double.IsFinite(options.StitchLength) || options.StitchLength < .1 || options.StitchLength > 20 ||
            !double.IsFinite(options.MinimumStitch) || options.MinimumStitch < 0 || options.MinimumStitch > options.StitchLength ||
            !double.IsFinite(options.FillAngle) || Math.Abs(options.FillAngle) > 360 || !Enum.IsDefined(options.Pattern))
            throw new ArgumentException("Проверьте параметры заливки: шаг рядов 0,1–10 мм; минимум не больше максимума стежка");
        var center = new PointMm((artwork.MinX + artwork.MaxX) / 2, (artwork.MinY + artwork.MaxY) / 2);
        var local = artwork.Contours.Select(c => c with { Points = c.Points.Select(p => new PointMm(p.X - center.X, p.Y - center.Y)).ToList() }).ToList();
        var validated = Validate(local);
        var paths = new List<List<PointMm>>();
        var warnings = artwork.Warnings.ToList();
        var total = 0; var shortStitches = 0;
        void AddPath(List<PointMm> path)
        {
            if (path.Count < 2) return;
            total += path.Count;
            if (total > Limit) throw new ArgumentException("Больше 500 000 стежков: увеличьте шаг рядов или длину стежка");
            paths.Add(path);
        }
        void Pass(double angle, double spacing)
        {
            var rad = angle * Math.PI / 180; var cos = Math.Cos(rad); var sin = Math.Sin(rad);
            PointMm Rotate(PointMm p) => new(p.X * cos + p.Y * sin, -p.X * sin + p.Y * cos);
            PointMm Restore(PointMm p) => new(p.X * cos - p.Y * sin + center.X, p.X * sin + p.Y * cos + center.Y);
            var rings = validated.Select(r => new Ring(r.Points.Select(Rotate).ToList())).ToList();
            var geometry = new Geometry(rings);
            var min = rings.Min(r => r.Points.Min(p => p.Y)); var max = rings.Max(r => r.Points.Max(p => p.Y));
            var rowCount = Math.Ceiling((max - min) / spacing);
            if (rowCount > 100000) throw new ArgumentException("Больше 100 000 рядов: увеличьте шаг заливки");
            // A cell contains consecutive rows with one-to-one interval connectivity.
            // Splits/merges at holes end a cell, so opposite sides are sewn separately.
            var cells = new List<List<List<PointMm>>>();
            var previous = new List<(List<PointMm> Span, int Cell)>();
            int plannedPoints = 0;
            var generatedRows = new List<double>();
            for (var row = 0; row < (int)rowCount; row++) generatedRows.Add(min + (row + .5) * (max - min) / rowCount);
            geometry.Charge((long)generatedRows.Count * rings.Count);
            // Ensure disconnected tiny islands get a scanline even if they fall between global rows.
            foreach (var ring in rings)
            {
                var depth = rings.Count(other => !ReferenceEquals(other, ring) && new Geometry([other]).Contains(ring.Points[0]));
                if (depth % 2 == 1) continue;
                var lo = ring.Points.Min(p => p.Y); var hi = ring.Points.Max(p => p.Y);
                if (!generatedRows.Any(y => y > lo && y < hi)) generatedRows.Add((lo + hi) / 2);
            }
            generatedRows.Sort();
            var rowIndex = 0;
            foreach (var y in generatedRows)
            {
                geometry.Charge(rings.Sum(r => r.Points.Count));
                var intersections = new List<double>();
                foreach (var ring in rings)
                    for (var i = 0; i < ring.Points.Count; i++)
                    {
                        var a = ring.Points[i]; var b = ring.Points[(i + 1) % ring.Points.Count];
                        // Half-open crossing rule counts a shared vertex only once.
                        if ((a.Y > y) != (b.Y > y)) intersections.Add(a.X + (y - a.Y) * (b.X - a.X) / (b.Y - a.Y));
                    }
                intersections.Sort();
                if (intersections.Count % 2 != 0) throw new ArgumentException("Не удалось построить заливку: проверьте замкнутость DXF");
                var spans = new List<List<PointMm>>();
                for (var i = 0; i < intersections.Count; i += 2)
                    if (intersections[i + 1] - intersections[i] > Epsilon)
                        spans.Add(Row(intersections[i], intersections[i + 1], y, rowIndex, options));
                rowIndex++;
                var parents = spans.Select(_ => new List<int>()).ToArray();
                var children = new int[previous.Count];
                geometry.Charge((long)spans.Count * previous.Count);
                for (int i = 0; i < spans.Count; i++)
                    for (int j = 0; j < previous.Count; j++)
                        if (Math.Min(spans[i][^1].X, previous[j].Span[^1].X) -
                            Math.Max(spans[i][0].X, previous[j].Span[0].X) > Epsilon)
                        { parents[i].Add(j); children[j]++; }
                var next = new List<(List<PointMm> Span, int Cell)>();
                for (int i = 0; i < spans.Count; i++)
                {
                    int cell;
                    if (parents[i].Count == 1 && children[parents[i][0]] == 1)
                        cell = previous[parents[i][0]].Cell;
                    else { cell = cells.Count; cells.Add([]); }
                    cells[cell].Add(spans[i]); next.Add((spans[i],cell));
                    plannedPoints += spans[i].Count;
                    if (total + plannedPoints > Limit) throw new ArgumentException("Больше 500 000 стежков: увеличьте шаг рядов или длину стежка");
                }
                previous = next;
            }
            foreach (var cell in cells)
            {
                var current = new List<PointMm>();
                for (int row = 0; row < cell.Count; row++)
                {
                    var span = cell[row];
                    if (row % 2 == 1) span.Reverse();
                    if (current.Count > 0)
                    {
                        var connection = geometry.Connect(current[^1], span[0]);
                        if (connection is null) { AddPath(current.Select(Restore).ToList()); current = []; }
                        else
                        {
                            // Adjacent rows in the same cell only; never loop around a hole to another cell.
                            for (var i = 1; i < connection.Count; i++)
                                current.AddRange(SplitEdge(connection[i - 1], connection[i], options.StitchLength - .002).Skip(1));
                        }
                    }
                    if (current.Count == 0) current.Add(span[0]);
                    current.AddRange(span.Skip(1));
                    if (total + current.Count > Limit) throw new ArgumentException("Больше 500 000 стежков: увеличьте шаг рядов или длину стежка");
                }
                AddPath(current.Select(Restore).ToList());
            }
        }
        if (options.Underlay) Pass(options.FillAngle + 90, options.RowSpacing * 3);
        Pass(options.FillAngle, options.RowSpacing);
        foreach (var contour in local.Where(c => !c.Closed || options.OutlineAfter))
        {
            var points = contour.Points.ToList();
            if (contour.Closed && points[0].DistanceTo(points[^1]) > Epsilon) points.Add(points[0]);
            if (!contour.Closed && contour.LineWidth > 0)
            {
                AddPath(ZigzagLine.Generate(points,contour.LineWidth,options.StitchLength,contour.ZigzagDensity).Select(p => new PointMm(p.X+center.X,p.Y+center.Y)).ToList());
                continue;
            }
            var path = new List<PointMm>();
            for (var i = 1; i < points.Count; i++) path.AddRange(SplitEdge(points[i - 1], points[i], options.StitchLength - .002).Skip(i == 1 ? 0 : 1));
            AddPath(path.Select(p => new PointMm(p.X + center.X, p.Y + center.Y)).ToList());
        }
        var code = new System.Text.StringBuilder("(DXF tatami embroidery)\nG21G90G94\nM100\nM5\n");
        code.AppendLine(FormattableString.Invariant($"(Pattern {options.Pattern} seed {options.Seed})"));
        code.AppendLine(FormattableString.Invariant($"(Rows {options.RowSpacing:0.###} angle {options.FillAngle:0.###})"));
        code.AppendLine(FormattableString.Invariant($"(Stitch max {options.StitchLength:0.###} min {options.MinimumStitch:0.###})"));
        var stitches = 0; var sections = 0;
        static PointMm Round(PointMm p) => new(Math.Round(p.X, 3), Math.Round(p.Y, 3));
        static string XY(PointMm p) => FormattableString.Invariant($"X{p.X:0.###}Y{p.Y:0.###}");
        foreach (var path in paths)
        {
            var rounded = new List<PointMm>();
            foreach (var p in path.Select(Round)) if (rounded.Count == 0 || p != rounded[^1]) rounded.Add(p);
            if (rounded.Count < 2) continue;
            if (sections > 0 && options.TrimBetween) code.AppendLine("M8");
            code.AppendLine($"(Section {++sections})"); code.AppendLine("G0" + XY(rounded[0]));
            code.AppendLine(FormattableString.Invariant($"M3S{options.Pwm}\nG1F{options.Feed:0.###}"));
            for (var i = 1; i < rounded.Count; i++)
            {
                var length = rounded[i - 1].DistanceTo(rounded[i]);
                if (length > options.StitchLength + 1e-9) throw new ArgumentException("Длина стежка после округления превышает максимум");
                if (length < options.MinimumStitch) shortStitches++;
                code.AppendLine("G1" + XY(rounded[i]));
                if (++stitches > Limit) throw new ArgumentException("Больше 500 000 стежков");
            }
        }
        if (stitches == 0) throw new ArgumentException("Заливка не содержит стежков: проверьте размер области и шаг рядов");
        code.AppendLine("M30");
        if (shortStitches > 0) warnings.Add($"{shortStitches} стежков короче желаемого минимума: границы и соединения. Максимальная длина соблюдена.");
        if (local.Any(c => !c.Closed)) warnings.Add("Открытые контуры вышиваются отдельно после заливки.");
        warnings.Add("Заливка не пересекает внутренние кольца области.");
        return new(code.ToString(), artwork with { Warnings = warnings }, stitches, sections);
    }

    private static IEnumerable<PointMm> SplitEdge(PointMm a, PointMm b, double maximum)
    {
        var countValue = Math.Max(1, Math.Ceiling(a.DistanceTo(b) / maximum));
        if (countValue > Limit) throw new ArgumentException("Слишком длинное ребро для выбранного стежка");
        var count = (int)countValue;
        for (var i = 0; i <= count; i++) yield return new(a.X + (b.X - a.X) * i / count, a.Y + (b.Y - a.Y) * i / count);
    }
}
