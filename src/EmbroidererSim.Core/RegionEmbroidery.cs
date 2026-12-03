using System.Text;

namespace EmbroidererSim.Core;

/// <summary>Emit each region independently, preserving fill holes and explicit M6 thread changes.</summary>
public static class RegionEmbroidery
{
    public const int DefaultFill = 0x128988;
    public const int DefaultOutline = 0x243D36;
    public static ImportResult Generate(VectorArtwork artwork, ImportOptions options)
    {
        var output = new StringBuilder("(DXF regions embroidery)\nG21G90G94\nM100\nM5\n");
        var warnings = artwork.Warnings.ToList();
        int? color = null; int stitches = 0, sections = 0;
        void Append(ImportResult result, int rgb, string label)
        {
            if (color != rgb)
            {
                if (color is not null) output.AppendLine("M6");
                output.AppendLine($"(THREAD #{rgb & 0xffffff:X6})");
            }
            else if (sections > 0 && options.TrimBetween) output.AppendLine("M8");
            color = rgb; output.AppendLine($"({label})");
            foreach (var line in result.Gcode.Replace("\r", "").Split('\n'))
                if (line.Length > 0 && line is not ("M30" or "M100" or "M5" or "G21G90G94")) output.AppendLine(line);
            stitches += result.StitchCount; sections += result.ContourCount;
            if (stitches > 500000) throw new ArgumentException("Больше 500 000 стежков: увеличьте шаг или длину стежка");
            warnings.AddRange(result.Artwork.Warnings);
        }
        // Artwork is already transformed. DrawingOrigin with identity parameters retains its coordinates.
        var identity = options with { Scale = 1, Rotation = 0, X = 0, Y = 0, Anchor = ImportAnchor.DrawingOrigin, MirrorX = false, JoinEndpoints = false };
        foreach (var region in artwork.Regions!)
        {
            var style = region.Style;
            var local = artwork with { Contours = region.Rings, Regions = null, Warnings = [] };
            var settings = identity with { Pattern = style.Pattern ?? options.Pattern,
                FillAngle = style.Angle ?? options.FillAngle, RowSpacing = style.Spacing ?? options.RowSpacing, OutlineAfter = false };
            if (style.Fill ?? options.Mode == EmbroideryMode.Tatami)
                Append(TatamiFill.Generate(local, settings), style.FillRgb ?? DefaultFill, $"Region {region.Id} fill");
            if (style.Outline ?? (options.Mode == EmbroideryMode.Outline || options.OutlineAfter))
                Append(EmbroideryGenerator.Generate(local, settings with { Mode = EmbroideryMode.Outline }),
                    style.OutlineRgb ?? DefaultOutline, $"Region {region.Id} outline");
        }
        var open = artwork.Contours.Where(c => !c.Closed).ToList();
        if (open.Count > 0) Append(EmbroideryGenerator.Generate(artwork with { Contours = open, Regions = null, Warnings = [] },
            identity with { Mode = EmbroideryMode.Outline }), DefaultOutline, "Open lines");
        if (stitches == 0) throw new ArgumentException("Нет стежков: включите заливку или обводку хотя бы одной области");
        output.AppendLine("M30");
        return new(output.ToString(), artwork with { Warnings = warnings.Distinct().ToList() }, stitches, sections);
    }
}
