using System.Text;

namespace EmbroidererSim.Core;

/// <summary>Emit each region independently, preserving fill holes and explicit M6 thread changes.</summary>
public static class RegionEmbroidery
{
    public const int DefaultFill = 0x128988;
    public const int DefaultOutline = 0x243D36;
    public static ImportResult Generate(VectorArtwork artwork, ImportOptions options)
    {
        artwork = ThreadPalette.Ensure(artwork);
        if (artwork.Threads!.Count == 0) throw new ArgumentException("Добавьте нить на вкладке «Нити» и назначьте её траекториям.");
        var output = new StringBuilder("(DXF regions embroidery)\nG21G90G94\nM100\nM5\n");
        var warnings = artwork.Warnings.ToList();
        int? activeThread = null; int stitches = 0, sections = 0;
        void Append(ImportResult result, int rgb, int threadNumber, string label, string pathId, int trajectoryNumber, bool continuous = false)
        {
            if (activeThread != threadNumber)
            {
                if (activeThread is not null) output.AppendLine("M6");
                output.AppendLine($"(NEEDLE {threadNumber})");
                output.AppendLine($"(THREAD #{rgb & 0xffffff:X6})");
            }
            else if (sections > 0 && !continuous) output.AppendLine("M8");
            output.AppendLine($"(TRAJECTORY {trajectoryNumber})");
            activeThread = threadNumber; output.AppendLine($"(PATH {pathId})"); output.AppendLine($"({label})");
            foreach (var line in result.Gcode.Replace("\r", "").Split('\n'))
                if (line.Length > 0 && line is not ("M30" or "M100" or "M5" or "G21G90G94") &&
                    !(continuous && (line.StartsWith("G0") || line.StartsWith("M3") || line.StartsWith("G1F")))) output.AppendLine(line);
            stitches += result.StitchCount; sections += result.ContourCount;
            if (stitches > 500000) throw new ArgumentException("Больше 500 000 стежков: увеличьте шаг или длину стежка");
            warnings.AddRange(result.Artwork.Warnings);
        }
        // Artwork is already transformed. DrawingOrigin with identity parameters retains its coordinates.
        var identity = options with { Scale = 1, Rotation = 0, X = 0, Y = 0, Anchor = ImportAnchor.DrawingOrigin, MirrorX = false, JoinEndpoints = false };
        var regions = artwork.Regions!.ToDictionary(r => r.Id);
        EmbroideryTrajectory? previous = null;
        foreach (var trajectory in ThreadPalette.Schedule(TrajectoryPlanner.Build(artwork, options)))
        {
            if (trajectory.RegionId == 0)
            {
                Append(EmbroideryGenerator.Generate(artwork with { Contours = [new(trajectory.Points,"Линия",false, LineWidth: trajectory.LineWidth, ZigzagDensity: trajectory.ZigzagDensity)], Regions = null, Warnings = [] },
                    identity with { Mode = EmbroideryMode.Outline }), trajectory.Rgb, trajectory.ThreadNumber, "Open lines", trajectory.Id, trajectory.Number);
                previous = trajectory; continue;
            }
            bool continuous = !trajectory.Fill && trajectory.LineWidth == 0 && previous is { Fill: false, LineWidth: 0 } && previous.RegionId == trajectory.RegionId &&
                previous.ThreadNumber == trajectory.ThreadNumber && previous.Points[^1].DistanceTo(trajectory.Points[0]) < .000001;
            var region = regions[trajectory.RegionId];
            var style = region.Style;
            var settings = identity with { Pattern = style.Pattern ?? options.Pattern,
                FillAngle = style.Angle ?? options.FillAngle, RowSpacing = style.Spacing ?? options.RowSpacing, OutlineAfter = false };
            var local = artwork with { Contours = region.Rings, Regions = null, Warnings = [] };
            if (trajectory.Fill)
                Append(TatamiFill.Generate(local, settings), trajectory.Rgb, trajectory.ThreadNumber, $"Region {region.Id} fill", trajectory.Id, trajectory.Number);
            else
            {
                if (trajectory.Points.Select(p => new PointMm(Math.Round(p.X,3),Math.Round(p.Y,3))).Distinct().Count() < 2)
                { warnings.Add($"Обводка {trajectory.Id} меньше точности G-code (0,001 мм), пропущена."); continue; }
                Append(EmbroideryGenerator.Generate(local with { Contours = [new(trajectory.Points, "Обводка", false, LineWidth: trajectory.LineWidth, ZigzagDensity: trajectory.ZigzagDensity)] }, settings with { Mode = EmbroideryMode.Outline }),
                    trajectory.Rgb, trajectory.ThreadNumber, $"Region {region.Id} outline", trajectory.Id, trajectory.Number, continuous);
            }
            previous = trajectory;
        }
        if (stitches == 0) throw new ArgumentException("Нет стежков: включите заливку или обводку хотя бы одной области");
        output.AppendLine("M30");
        return new(output.ToString(), artwork with { Warnings = warnings.Distinct().ToList() }, stitches, sections);
    }
}
