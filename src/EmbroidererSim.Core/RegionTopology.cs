using NetTopologySuite.Geometries;
using NetTopologySuite.Noding.Snapround;
using NetTopologySuite.Operation.Polygonize;
using NetTopologySuite.Operation.Union;

namespace EmbroidererSim.Core;

public sealed record RegionStyle(int? FillRgb = null, int? OutlineRgb = null, TatamiPattern? Pattern = null,
    double? Angle = null, double? Spacing = null, bool? Fill = null, bool? Outline = null, int? FillThread = null, int? OutlineThread = null);
public sealed record EmbroideryRegion(int Id, IReadOnlyList<VectorContour> Rings, RegionStyle Style, bool IsHole = false);

/// <summary>Node and dissolve linework, then extract bounded planar faces without overlapping interiors.</summary>
public static class RegionTopology
{
    public static bool Contains(IReadOnlyList<PointMm> ring, PointMm p)
    {
        bool inside = false;
        for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
        {
            var a = ring[i]; var b = ring[j];
            if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X) inside = !inside;
        }
        return inside;
    }

    public static bool Contains(EmbroideryRegion region, PointMm point) =>
        region.Rings.Count(r => Contains(r.Points, point)) % 2 == 1;

    public static VectorArtwork Repair(VectorArtwork source, bool includeHoles = false)
    {
        if (source.Contours.Sum(c => c.Points.Count) > 30000)
            throw new ArgumentException("Для исправления допускается до 30 000 вершин. Упростите DXF.");
        var factory = new GeometryFactory(new PrecisionModel(100000)); // 0.00001 mm input grid
        var lines = new List<Geometry>();
        var rings = new List<(VectorContour Ring, Polygon? Polygon)>();
        foreach (var contour in source.Contours)
        {
            var points = contour.Points.DistinctConsecutive().ToList();
            if (points.Count < 2) continue;
            if (contour.Closed && points[0] != points[^1]) points.Add(points[0]);
            var coordinates = points.Select(p => new Coordinate(p.X, p.Y)).ToArray();
            lines.Add(factory.CreateLineString(coordinates));
            if (contour.Closed && coordinates.Length >= 4)
            {
                var polygon = factory.CreatePolygon(coordinates);
                rings.Add((contour, polygon.IsValid ? polygon : null));
            }
        }
        if (lines.Count == 0) throw new ArgumentException("Нет рёбер для исправления");
        try
        {
            var noded = new GeometryNoder(factory.PrecisionModel).Node(lines);
            var unique = UnaryUnionOp.Union(noded.Cast<Geometry>().ToList());
            var polygonizer = new Polygonizer(); polygonizer.Add(unique);
            // Strict nesting remains a hole. Mere touching/overlap is not nesting.
            var depth = rings.Select(r => r.Polygon is null ? 0 : rings.Count(other =>
                other.Polygon is not null && !ReferenceEquals(other.Polygon, r.Polygon) &&
                other.Polygon.Covers(r.Polygon) && !other.Polygon.Boundary.Intersects(r.Polygon.Boundary))).ToArray();
            bool Filled(Polygon p)
            {
                if (rings.Count == 0) return true; // Closed faces assembled from open DXF lines.
                var q = p.InteriorPoint.Coordinate; var point = new PointMm(q.X, q.Y);
                var covering = Enumerable.Range(0, rings.Count).Where(i => Contains(rings[i].Ring.Points, point)).ToArray();
                return covering.Length > 0 && covering.Max(i => depth[i]) % 2 == 0;
            }
            var faces = polygonizer.GetPolygons().Cast<Polygon>().Where(p => p.Area > 1e-9 && p.IsValid).Where(p => includeHoles || Filled(p)).OrderBy(p => p.EnvelopeInternal.MinX).ThenBy(p => p.EnvelopeInternal.MinY).ThenBy(p => p.Area).ToList();
            if (polygonizer.GetInvalidRingLines().Count > 0) throw new ArgumentException("Остались некорректные кольца. Исправление не применено; проверьте DXF.");
            if (faces.Count == 0) throw new ArgumentException("Не удалось получить замкнутые области. Проверьте разрывы в DXF.");
            if (faces.Count > 2000) throw new ArgumentException("После исправления больше 2000 областей. Упростите DXF.");
            VectorContour Convert(LineString line, bool closed) => new(line.Coordinates.Select(c => new PointMm(c.X, c.Y)).ToList(), "Области", closed);
            var regions = faces.Select((p, i) =>
            {
                var q = p.InteriorPoint.Coordinate;
                var sourceRing = rings.Select(r => r.Ring).FirstOrDefault(r => Contains(r.Points, new(q.X, q.Y)) && r.FillRgb is not null)
                    ?? rings.Select(r => r.Ring).FirstOrDefault(r => Contains(r.Points, new(q.X, q.Y)));
                return new EmbroideryRegion(i + 1,
                    new[] { Convert(p.ExteriorRing, true) }.Concat(p.InteriorRings.Select(r => Convert(r, true))).ToList(),
                    new(FillRgb: sourceRing?.FillRgb, OutlineRgb: sourceRing?.OutlineRgb, Fill: Filled(p) ? null : false), IsHole: !Filled(p));
            }).ToList();
            var leftovers = polygonizer.GetDangles().Concat(polygonizer.GetCutEdges()).Select(l => Convert(l, false)).ToList();
            var warnings = source.Warnings.Append($"Исправлено: {regions.Count} независимых областей. Общие рёбра разделены; DXF на диске не изменён.").ToList();
            var tiny = faces.Count(p => p.Area < .01);
            if (tiny > 0) warnings.Add($"Очень маленьких областей (<0,01 мм² исходника): {tiny}. Они сохранены; при необходимости отключите их в списке «Области».");
            if (leftovers.Count > 0) warnings.Add($"Незамкнутых остатков: {leftovers.Count}; они сохранены как контурные линии.");
            return source with { Contours = regions.SelectMany(r => r.Rings).Concat(leftovers).ToList(), Regions = regions, Warnings = warnings };
        }
        catch (TopologyException ex) { throw new ArgumentException("Исправить автоматически не удалось: " + ex.Message, ex); }
    }

    private static IEnumerable<PointMm> DistinctConsecutive(this IEnumerable<PointMm> points)
    {
        PointMm? previous = null;
        foreach (var p in points)
        {
            if (!double.IsFinite(p.X) || !double.IsFinite(p.Y) || Math.Abs(p.X) > 1e6 || Math.Abs(p.Y) > 1e6)
                throw new ArgumentException("Координаты вне допустимого диапазона исправления");
            if (p != previous) { yield return p; previous = p; }
        }
    }
}
