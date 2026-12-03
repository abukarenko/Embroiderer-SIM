using EmbroidererSim.Core;

static void Check(bool value, string message) { if (!value) throw new Exception(message); }
var d = DesignDocument.Parse("G21G90\nG0X10Y5\nG1X11F1000\nG91\nG1Y2\nM6\nG1X-1\nG92X0Y0\nG90\nG1X1Y1");
Check(d.Segments.Count == 5 && d.Stitches == 4, "Stitch and jump classification");
Check(d.Segments[0].Jump && d.Segments[0].To == new PointMm(10, 5), "Absolute rapid");
Check(d.Segments[2].To == new PointMm(11, 7), "Relative movement");
Check(d.Segments[3].Thread == 1 && d.Segments[3].To == new PointMm(10, 7), "Thread change");
Check(d.Segments[4].To == new PointMm(11, 8), "G92 coordinate offset");
var inches = DesignDocument.Parse("G20\nG1X1");
Check(Math.Abs(inches.Width - 25.4) < 0.00001, "Inch conversion");
var comments = DesignDocument.Parse("(G1X100)\n$39=10\nG1X1 ; G1Y200\nG1X1");
Check(comments.Segments.Count == 1 && comments.Height == 0, "Comments, settings and zero length");
var unsupported = DesignDocument.Parse("G2X1I1");
Check(unsupported.Warnings.Count == 1 && unsupported.Segments.Count == 0, "Unsupported preview geometry is not fabricated");
Console.WriteLine("8 geometry checks passed");

var artwork = new VectorArtwork([new VectorContour([new(10, 20), new(20, 20), new(20, 30)], "a", false)], [], "mm");
var transformed = EmbroideryGenerator.Transform(artwork, new(Scale: 2, Rotation: 90, X: 5, Y: 7));
Check(transformed.Contours[0].Points[0].DistanceTo(new(15, -3)) < 1e-8, "Scale, rotation and center placement");
var lower = EmbroideryGenerator.Transform(artwork, new(Scale: 2, Rotation: 90, X: 100, Y: 200, Anchor: ImportAnchor.LowerLeft));
Check(Math.Abs(lower.MinX - 100) < 1e-8 && Math.Abs(lower.MinY - 200) < 1e-8, "Lower-left anchor after rotation");
var original = EmbroideryGenerator.Transform(artwork, new(Scale: 2, X: 5, Y: 7, Anchor: ImportAnchor.DrawingOrigin));
Check(original.Contours[0].Points[0] == new PointMm(25, 47), "Original drawing origin");
var mirror = EmbroideryGenerator.Transform(artwork, new(MirrorX: true));
Check(mirror.Contours[0].Points[0] == new PointMm(5, -5), "Mirror around drawing center");
VectorContour[] pieces = [new([new(0, 0), new(1, 0)], "a", false), new([new(1, 1), new(1, 0)], "a", false),
    new([new(0, 1), new(1, 1)], "a", false), new([new(0, 0), new(0, 1)], "a", false)];
var joined = EmbroideryGenerator.Join(pieces);
Check(joined.Count == 1 && joined[0].Closed && joined[0].Points.Count == 5, "Join reversed LINEs into a closed contour");
var layered = EmbroideryGenerator.Join([pieces[0], new([new(1, 0), new(2, 0)], "b", false)]);
Check(layered.Count == 2, "Do not join different DXF layers");
var square = EmbroideryGenerator.Resample([new(0, 0), new(10, 0), new(10, 6), new(0, 6), new(0, 0)], 2);
Check(square.Count == 17 && square.Contains(new(10, 0)) && square.Contains(new(10, 6)), "Keep sharp corners and closing stitch");
var circle = Enumerable.Range(0, 501).Select(i => new PointMm(10 * Math.Cos(i * Math.PI * 2 / 500), 10 * Math.Sin(i * Math.PI * 2 / 500))).ToList();
var round = EmbroideryGenerator.Resample(circle, 2);
Check(round.Count <= 34 && round[0].DistanceTo(round[^1]) < 1e-8, "Resample curves without microscopic tessellation stitches");
Check(round.Zip(round.Skip(1)).All(p => p.First.DistanceTo(p.Second) <= 2.000001), "Maximum curve stitch length");
var generated = EmbroideryGenerator.Generate(new(pieces, [], "mm"), new(Anchor: ImportAnchor.LowerLeft, StitchLength: 0.5));
var preview = DesignDocument.Parse(generated.Gcode);
Check(generated.ContourCount == 1 && generated.StitchCount == 8 && preview.Stitches == 8, "Joined contour G-code and preview agree");
Check(generated.Gcode.Contains("M100") && generated.Gcode.Contains("M3S740") && generated.Gcode.TrimEnd().EndsWith("M30") && !generated.Gcode.Contains("M8"), "Firmware-specific initialization and ending");
var separate = EmbroideryGenerator.Generate(new([pieces[0], new([new(5, 0), new(6, 0)], "a", false)], [], "mm"), new(JoinEndpoints: false));
Check(separate.Gcode.Split('\n').Count(line => line.Trim() == "M8") == 1, "Trim between separated contours only");
var noTrim = EmbroideryGenerator.Generate(new([pieces[0], new([new(5, 0), new(6, 0)], "a", false)], [], "mm"), new(TrimBetween: false));
Check(!noTrim.Gcode.Contains("M8"), "Optional inter-contour trim");
Check(preview.Segments.Where(segment => !segment.Jump).All(segment => segment.From.DistanceTo(segment.To) <= 0.502), "G-code rounding preserves maximum stitch within 0.002 mm");
try { EmbroideryGenerator.Generate(artwork, new(StitchLength: 0)); throw new Exception("Accepted zero stitch length"); } catch (ArgumentException) { }
try { EmbroideryGenerator.Generate(artwork, new(Scale: double.NaN)); throw new Exception("Accepted nonfinite scale"); } catch (ArgumentException) { }
Console.WriteLine("16 vector import/generation checks passed");
FillTests.Run();
Check(GrblSettings.All.Count == 49 && GrblSettings.All.Select(s => s.Id).Distinct().Count() == 49, "GRBL catalog covers 49 unique reported settings");
GrblSettings.Validate(110, 2400); GrblSettings.Validate(120, 100); GrblSettings.Validate(40, 0);
foreach (var (id, value) in new[] { (110, 0d), (120, double.NaN), (40, 11d), (6, 2d), (0, 2d), (32, 1d) })
{
    try { GrblSettings.Validate(id, value); throw new Exception("Accepted invalid GRBL input"); } catch (ArgumentException) { }
}
Console.WriteLine("GRBL settings catalog and input validation passed");
if (args.Length == 4 && args[0] is "--generate-dxf" or "--generate-fill-dxf")
{
    var input = await DxfReader.Read(args[1], args[2]);
    var options = args[0] == "--generate-fill-dxf"
        ? new ImportOptions(Mode: EmbroideryMode.Tatami, StitchLength: 3)
        : new ImportOptions(Anchor: ImportAnchor.LowerLeft, StitchLength: 1, Feed: 1000);
    var converted = EmbroideryGenerator.Generate(input, options);
    await File.WriteAllTextAsync(args[3], converted.Gcode);
    Console.WriteLine($"DXF pipeline: {converted.ContourCount} contours, {converted.StitchCount} stitches -> {args[3]}");
}

if (args.Length == 3 && args[0] == "--generate-fill")
{
    var input = await DxfReader.Read(args[1], Path.Combine(args[1], "examples", "dxf-mini.dxf"));
    var result = EmbroideryGenerator.Generate(input, new(Anchor: ImportAnchor.LowerLeft, Mode: EmbroideryMode.Tatami, RowSpacing: .4, FillAngle: 0, StitchLength: .5, MinimumStitch: .1));
    await File.WriteAllTextAsync(args[2], result.Gcode);
    Console.WriteLine($"Tatami pipeline: {result.StitchCount} stitches");
}

if (args.Length == 2 && args[0] == "--test-session")
{
    using var session = new FirmwareSession();
    var readySignal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var endSignal = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
    session.Message += message => { if (message.GetProperty("type").GetString() == "ready") readySignal.TrySetResult(); };
    session.Ended += code => endSignal.TrySetResult(code);
    session.Start(args[1], "invalid-variant");
    Check(await endSignal.Task.WaitAsync(TimeSpan.FromSeconds(10)) != 0, "Failed worker reports exit");
    Check(!session.IsConnected, "Failed worker disconnects");
    session.Restart(args[1], "manual");
    await readySignal.Task.WaitAsync(TimeSpan.FromSeconds(10));
    Check(session.IsConnected, "Restart after failure");
    readySignal = new(TaskCreationOptions.RunContinuationsAsynchronously);
    session.Restart(args[1], "auto");
    await readySignal.Task.WaitAsync(TimeSpan.FromSeconds(10));
    Check(session.IsConnected, "Restart replaces a live worker");
    await session.Send(new { op = "quit" });
    Console.WriteLine("4 firmware session recovery checks passed");
}
