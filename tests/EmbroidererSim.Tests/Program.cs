using EmbroidererSim.Core;

static void Check(bool value, string message) { if (!value) throw new Exception(message); }
var journal = new BoundedJournal();
for (int i=0;i<20000;i++) journal.Add($"event {i}");
Check(journal.Count == 1500 && journal.Text.StartsWith("event 18500") && journal.Text.EndsWith("event 19999"),"Journal keeps exact bounded tail");
journal.Add(new string('x',1000000)); Check(journal.Text.Length < 180000,"Huge log message is bounded");
using (var inbox = new FirmwareInbox(32))
{
    for (int i=0;i<1000;i++) inbox.Add(1,System.Text.Json.JsonSerializer.SerializeToElement(new { type="state",index=i }));
    Check(inbox.Count == 0 && inbox.TakeState()!.Value.Message.GetProperty("index").GetInt32() == 999,"State snapshots coalesce without queue growth");
    var producer = Task.Run(() => { for (int i=0;i<500;i++) inbox.Add(1,System.Text.Json.JsonSerializer.SerializeToElement(new { type="stitch",index=i })); });
    int received = 0;
    while (!producer.IsCompleted || inbox.Count > 0)
    {
        if (inbox.TryTake(out var item)) Check(item.Message.GetProperty("index").GetInt32() == received++,"Bounded inbox preserves all stitches in order");
        else await Task.Delay(1);
        Check(inbox.Count <= 32,"Inbox capacity respected");
    }
    await producer; Check(received == 500,"No stitch events lost under backpressure");
    for (int i=0;i<32;i++) inbox.Add(1,System.Text.Json.JsonSerializer.SerializeToElement(new {type="stitch"}));
    var blocked = Task.Run(() => inbox.Add(1,System.Text.Json.JsonSerializer.SerializeToElement(new {type="stitch"})));
    inbox.Dispose(); await blocked.WaitAsync(TimeSpan.FromSeconds(3));
}
Console.WriteLine("Bounded journal, latest state, ordered events, capacity and cancellation passed");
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
Check(d.SegmentAtOrAfterLine(0)?.Line == 1 && d.SegmentAtOrAfterLine(2)?.Line == 2 && d.SegmentAtOrAfterLine(100) is null,"Browse finds next movement and handles program end");
Console.WriteLine("Geometry and code browsing checks passed");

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
var straightLine = new[] { new PointMm(0,0), new PointMm(10,0) };
Check(ZigzagLine.Generate(straightLine,0,2).SequenceEqual(EmbroideryGenerator.Resample(straightLine,2)),"Zero-width line remains running stitch");
foreach (double width in new[] {1.5,2.0})
{
    var zig = ZigzagLine.Generate(straightLine,width,3);
    Check(Math.Abs(zig.Max(p=>p.Y)-zig.Min(p=>p.Y)-width)<1e-8,"Zigzag width equals finished millimetres");
    Check(zig.Zip(zig.Skip(1)).All(p=>p.First.Y*p.Second.Y<0),"Zigzag alternates rails");
    foreach (var max in new[] {.5,2.0,3.0})
    {
        var lineArtwork = new VectorArtwork([new(straightLine,"line",false,LineWidth:width)],[],"mm",Regions:[],Threads:[new(1,0x123456)]);
        var zigResult = EmbroideryGenerator.Generate(lineArtwork,new(Anchor:ImportAnchor.DrawingOrigin,StitchLength:max));
        var zigPlan = DesignDocument.Parse(zigResult.Gcode);
        Check(zigPlan.Segments.Where(p=>!p.Jump).All(p=>p.From.DistanceTo(p.To)<=max+1e-8),"Zigzag rounded stitch maximum");
        Check(Math.Abs(zigPlan.Height-width)<.002,"Regional line keeps width");
        Check(EmbroideryGenerator.Transform(lineArtwork,new(Scale:3)).Contours[0].LineWidth==width,"Line width stays in finished mm after scale");
    }
}
foreach(double density in new[]{.5,1.25,2.5,5.0})
{
    var z=ZigzagLine.Generate([new(0,0),new(20,0)],2,3,density);
    Check(z.Count-1==(int)Math.Ceiling(40*density),"Density is full zigzag cycles per mm");
    var closed=ZigzagLine.Generate([new(0,0),new(6,0),new(6,5),new(0,5),new(0,0)],2,.5,density);
    Check(closed[0].DistanceTo(closed[^1])<1e-8 && closed.Zip(closed.Skip(1)).All(p=>p.First.DistanceTo(p.Second)<=.5),"Density preserves seam and stitch maximum");
}
var curvedRail=Enumerable.Range(0,101).Select(i=>new PointMm(10*Math.Cos(i*Math.PI/200),10*Math.Sin(i*Math.PI/200))).ToArray();
Check(ZigzagLine.Generate(curvedRail,2,20,.5).Count<25,"Curve tessellation does not override requested density");
var cornerZig = ZigzagLine.Generate([new(0,0),new(5,0),new(5,0),new(5,5)],2,2);
Check(cornerZig.All(p=>double.IsFinite(p.X)&&double.IsFinite(p.Y)) && cornerZig.All(p=>p.X>=-1 && p.X<=6 && p.Y>=-1 && p.Y<=6),"Corner normals have no miter spikes");
var closedRail = new[] {new PointMm(0,0),new PointMm(6,0),new PointMm(6,5),new PointMm(0,5),new PointMm(0,0)};
var closedZig = ZigzagLine.Generate(closedRail,2,3);
Check(closedZig[0].DistanceTo(closedZig[^1])<1e-8,"Closed zigzag joins same rail without seam gap");
Console.WriteLine("Zigzag: zero width, 1.5/2 mm width, alternating rails, rounded length bounds, scale and corners passed");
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

if (args.Length >= 2 && args[0] == "--test-regions")
{
    var root = args[1];
    var colors = await DxfReader.Read(root, Path.Combine(root, "examples", "colors1.dxf"));
    var repaired = RegionTopology.Repair(colors);
    Check(repaired.Regions?.Count == 15, $"colors1 must yield 15 noded faces, got {repaired.Regions?.Count}");
    Check(colors.Contours.All(c => c.FillRgb is not null) && repaired.Regions!.Select(r => r.Style.FillRgb).Distinct().Count() >= 5, "Associative DXF HATCH colours are inherited");
    Check(colors.Regions is null && colors.Contours.Count == 12, "Repair leaves original unchanged");
    var palette = new[] { 0xffff00, 0x00b5e4, 0xff0000, 0x92d050, 0x7030a0, 0xffc000 };
    repaired = repaired with { Regions = repaired.Regions!.Select((r, i) => r with { Style = new(palette[i % palette.Length], 0x111111, (TatamiPattern)(i % 4), 15 * (i % 6), .6, true, true) }).ToList() };
    repaired = ThreadPalette.Ensure(repaired);
    var regionGenerated = EmbroideryGenerator.Generate(repaired, new(Scale: .5, X: 3, Y: 4, Mode: EmbroideryMode.Tatami, StitchLength: 3));
    var plan = DesignDocument.Parse(regionGenerated.Gcode);
    Check(plan.Stitches == regionGenerated.StitchCount && plan.ThreadColors.Count == 7, "Six fill spools and one outline spool replace repeated per-region changes");
    Check(plan.Segments.Where(s => !s.Jump).All(s => s.From.DistanceTo(s.To) <= 3.000001), "Regional stitch length bound");
    Check(regionGenerated.Gcode.Contains("M6") && plan.ThreadColors.Values.Contains(0x111111), "Separate outline thread and M6");
    foreach (var region in regionGenerated.Artwork.Regions!)
    {
        var originalRegion = repaired.Regions!.Single(r => r.Id == region.Id);
        Check(region.Style == originalRegion.Style, "Transform retains style");
    }
    var polyFactory = new NetTopologySuite.Geometries.GeometryFactory();
    var polygons = repaired.Regions!.Select(r => polyFactory.CreatePolygon(
        polyFactory.CreateLinearRing(r.Rings[0].Points.Select(p => new NetTopologySuite.Geometries.Coordinate(p.X,p.Y)).ToArray()),
        r.Rings.Skip(1).Select(h => polyFactory.CreateLinearRing(h.Points.Select(p => new NetTopologySuite.Geometries.Coordinate(p.X,p.Y)).ToArray())).ToArray())).ToArray();
    for (int i = 0; i < polygons.Length; i++) for (int j = i + 1; j < polygons.Length; j++)
        Check(polygons[i].Intersection(polygons[j]).Area < 1e-7, "Repaired faces must not overlap");
    VectorContour Box(double a, double b, double c, double d) => new([new(a,b),new(c,b),new(c,d),new(a,d),new(a,b)],"test",true);
    var hole = RegionTopology.Repair(new([Box(0,0,10,10),Box(3,3,7,7)],[],"mm"));
    Check(hole.Regions!.Count == 1 && hole.Regions[0].Rings.Count == 2 && !RegionTopology.Contains(hole.Regions[0],new(5,5)), "Nested ring remains a hole");
    var overlap = RegionTopology.Repair(new([Box(0,0,4,4),Box(2,0,6,4)],[],"mm"));
    Check(overlap.Regions!.Count == 3, "Overlap is split into three faces, including intersection");
    var bowtie = RegionTopology.Repair(new([new([new(0,0),new(4,4),new(0,4),new(4,0),new(0,0)],"test",true)],[],"mm"));
    Check(bowtie.Regions!.Count == 2, "Self intersection splits into two faces");
    var duplicate = RegionTopology.Repair(new([Box(0,0,4,4),Box(0,0,4,4)],[],"mm"));
    Check(duplicate.Regions!.Count == 1, "Coincident edges dissolved");
    var touching = RegionTopology.Repair(new([Box(0,0,4,4),Box(4,0,8,4)],[],"mm"));
    Check(touching.Regions!.Count == 2, "Shared boundary becomes two independent regions");
    EmbroideryGenerator.Generate(touching,new(Mode:EmbroideryMode.Tatami));
    var pathOptions = new ImportOptions(Mode:EmbroideryMode.Tatami, OutlineAfter:true);
    var paths = TrajectoryPlanner.Build(touching,pathOptions);
    Check(paths.Count(p => !p.Fill) == 4, "Shared edge splits both rings into separate boundary chains");
    var unique = TrajectoryPlanner.RemoveDuplicateOutlines(touching,pathOptions,out var removedPaths);
    Check(removedPaths == 1, "Shared boundary removed exactly once regardless of direction");
    Check(TrajectoryPlanner.Build(unique,pathOptions).Count(p => p.Fill && p.Enabled) == 2, "Dedup preserves both fills");
    var openWithRegions = touching with { Contours = touching.Contours.Concat(new[] { new VectorContour([new(0,0),new(1,0)],"open",false) }).ToArray() };
    var dedupWithLine = TrajectoryPlanner.RemoveDuplicateOutlines(openWithRegions,pathOptions,out _);
    Check(TrajectoryPlanner.Build(dedupWithLine,pathOptions).Where(p=>p.RegionId==0).All(p=>p.Enabled),"Outline dedup does not disable open lines");
    TrajectoryPlanner.RemoveDuplicateOutlines(unique,pathOptions,out var removedAgain);
    Check(removedAgain == 0, "Dedup is idempotent");
    var disabled = paths.First(p => !p.Fill);
    var excluded = touching with { TrajectoryEnabled = new Dictionary<string,bool> { [disabled.Id] = false } };
    var excludedPlan = DesignDocument.Parse(EmbroideryGenerator.Generate(excluded,pathOptions).Gcode);
    Check(!excludedPlan.Segments.Any(s => s.PathId == disabled.Id), "Disabled path never reaches G-code");
    Check(excludedPlan.Segments.Any(s => s.PathId == paths.First(p => p.Fill).Id), "Fill path metadata preserved");

    var open = RegionTopology.Repair(new([Box(0,0,4,4),new([new(6,0),new(8,0)],"test",false)],[],"mm"));
    Check(open.Contours.Any(c => !c.Closed), "Open leftovers preserved");
    var numbered = ThreadPalette.Ensure(touching);
    numbered = numbered with { Threads = [new(1,0xff0000),new(2,0x000000),new(3,0xff0000)],
        Regions = numbered.Regions!.Select((r,i) => r with { Style = r.Style with { FillThread = i==0 ? 1 : 3, OutlineThread = 2, Fill = true, Outline = true } }).ToList() };
    var numberedPlan = DesignDocument.Parse(EmbroideryGenerator.Generate(numbered,pathOptions).Gcode);
    Check(numberedPlan.ThreadNumbers.OrderBy(p => p.Key).Select(p => p.Value).SequenceEqual(new[] {1,3,2}), "Different spool numbers stay distinct even with identical RGB; fills precede outlines");
    Check(numberedPlan.ThreadColors[0] == numberedPlan.ThreadColors[1], "Separate same-color spools retain their colors");
    var schedule = ThreadPalette.Schedule(TrajectoryPlanner.Build(numbered,pathOptions));
    Check(!schedule.SkipWhile(p => p.Fill).Any(p => p.Fill), "All fills before all outlines");
    var shared = numbered with { Regions = numbered.Regions.Select(r => r with { Style = r.Style with { OutlineThread = 1 } }).ToList() };
    var sharedPlan = DesignDocument.Parse(EmbroideryGenerator.Generate(shared,pathOptions).Gcode);
    Check(sharedPlan.ThreadNumbers.OrderBy(p => p.Key).Select(p => p.Value).SequenceEqual(new[] {3,1}), "Common thread joins fill and outline stages without another M6");
    var recolored = shared with { Threads = shared.Threads!.Select(t => t.Number == 1 ? t with { Rgb = 0x0000ff } : t).ToList() };
    Check(TrajectoryPlanner.Build(recolored,pathOptions).Where(p => p.ThreadNumber == 1).All(p => p.Rgb == 0x0000ff), "Palette recolor updates every assigned trajectory");
    var scaledThreads = EmbroideryGenerator.Transform(recolored,pathOptions with { Scale = 2 });
    Check(scaledThreads.Threads!.SequenceEqual(recolored.Threads!), "Transform preserves spool catalog");
    var disabledThread = numbered with { TrajectoryEnabled = TrajectoryPlanner.Build(numbered,pathOptions).Where(p => p.ThreadNumber == 3).ToDictionary(p => p.Id,p => false) };
    Check(!DesignDocument.Parse(EmbroideryGenerator.Generate(disabledThread,pathOptions).Gcode).ThreadNumbers.Values.Contains(3), "Unused disabled spool causes no thread change");
    var stock = ThreadPalette.Ensure(numbered with { Threads = [new(8,0xffffff)] });
    Check(stock.Threads!.Count == 1 && stock.Regions!.All(r => r.Style.FillThread == 8 && r.Style.OutlineThread == 8), "Missing spool reassigns within fixed stock; DXF cannot add colors");
    var emptyStock = ThreadPalette.Ensure(stock with { Threads = [] });
    Check(emptyStock.Threads!.Count == 0 && TrajectoryPlanner.Build(emptyStock,pathOptions).All(p => p.ThreadNumber == 0), "Deleting last spool keeps empty catalog without resurrection");
    bool missingStockRejected = false;
    try { EmbroideryGenerator.Generate(emptyStock,pathOptions); } catch(ArgumentException ex) { missingStockRejected = ex.Message.Contains("Добавьте нить"); }
    Check(missingStockRejected,"No G-code with empty stock");
    var replenished = ThreadPalette.Ensure(emptyStock with { Threads = [new(1,0xff0000)] });
    Check(replenished.Regions!.All(r => r.Style.FillThread == 1 && r.Style.OutlineThread == 1), "Adding first spool repairs unassigned regions");
    var starSource = await DxfReader.Read(root,Path.Combine(root,"examples","dxf-star.dxf"));
    var star = RegionTopology.Repair(starSource,includeHoles:true);
    Check(star.Regions!.Count == 2 && star.Regions.Count(r => r.IsHole) == 1,"Star hole becomes separately selectable without losing outer hole geometry");
    star = star with { Threads = [new(1,0xffcc00),new(2,0x7030a0),new(3,0x128988)], Regions = star.Regions.Select(r => r with { Style = r.IsHole
        ? new(FillThread:1,OutlineThread:2,Fill:true,Outline:true)
        : new(FillThread:3,OutlineThread:1,Fill:true,Outline:true) }).ToList() };
    star = ThreadPalette.Ensure(star);
    var starPaths = TrajectoryPlanner.Build(star,pathOptions);
    var thickOutline = starPaths.First(p=>!p.Fill);
    var thickStar = star with { TrajectoryWidths = new Dictionary<string,double> { [thickOutline.Id]=2 }, TrajectoryDensities = new Dictionary<string,double> { [thickOutline.Id]=2.5 } };
    var projectOptions=pathOptions with { Scale=1.2, Rotation=27, StitchLength=3, Pattern=TatamiPattern.Herringbone, Underlay=true };
    var projectFile=Path.Combine("artifacts","roundtrip.embsim");
    Directory.CreateDirectory("artifacts");
    var projectCode=EmbroideryGenerator.Generate(thickStar,projectOptions).Gcode;
    new EmbroideryProject(thickStar,projectOptions,"missing-original.dxf",Gcode:projectCode+"\n(custom edit)").Save(projectFile);
    var reopenedProject=EmbroideryProject.Load(projectFile);
    Check(EmbroideryGenerator.Generate(reopenedProject.Artwork,reopenedProject.Options).Gcode==projectCode,"Project round trip preserves complete design and generated code");
    Check(reopenedProject.Gcode==projectCode+"\n(custom edit)","Project retains edited G-code separately");
    Check(reopenedProject.Artwork.TrajectoryDensities?[thickOutline.Id]==2.5,"Project preserves zigzag density");
    Check(reopenedProject.Artwork.TrajectoryWidths?[thickOutline.Id]==2,"Project preserves outline widths");
    var legacyJson=System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(projectFile))!;
    legacyJson["Artwork"]!.AsObject().Remove("TrajectoryDensities");
    foreach(var contour in legacyJson["Artwork"]!["Contours"]!.AsArray()) contour!.AsObject().Remove("ZigzagDensity");
    File.WriteAllText(projectFile+".legacy",legacyJson.ToJsonString());
    var legacyProject=EmbroideryProject.Load(projectFile+".legacy");
    Check(TrajectoryPlanner.Build(legacyProject.Artwork,legacyProject.Options).All(p=>p.ZigzagDensity==1.25),"Older projects get default density");
    var transformedThick = EmbroideryGenerator.Transform(thickStar,new(Scale:2,Rotation:27));
    Check(TrajectoryPlanner.Build(transformedThick,pathOptions).Single(p=>p.Id==thickOutline.Id).LineWidth==2,"Outline width survives transforms in finished mm");
    Check(TrajectoryPlanner.Build(thickStar,pathOptions).Where(p=>p.Id!=thickOutline.Id).All(p=>p.LineWidth==0),"Outline width affects only chosen operation");
    var thickGenerated = EmbroideryGenerator.Generate(thickStar,pathOptions with {StitchLength=3});
    var thickSegments = DesignDocument.Parse(thickGenerated.Gcode).Segments.Where(p=>!p.Jump && p.PathId==thickOutline.Id).ToList();
    Check(thickSegments.Count>10 && thickSegments.All(p=>p.From.DistanceTo(p.To)<=3.000001),"Thick outline emitted with bounded stitch length");
    Check(thickSegments[0].From.DistanceTo(thickSegments[^1].To)<.002,"Generated closed outline seam is closed");
    Check(starPaths.Select(p => p.Number).SequenceEqual(Enumerable.Range(1,starPaths.Count)), "Sequential trajectory numbers");
    var disabledNumbered = star with { TrajectoryEnabled = new Dictionary<string,bool> { [starPaths[0].Id] = false } };
    Check(TrajectoryPlanner.Build(disabledNumbered,pathOptions).Select(p => (p.Id,p.Number)).SequenceEqual(starPaths.Select(p => (p.Id,p.Number))), "Disabled paths retain numbering");
    var numberedCode = RegionEmbroidery.Generate(star,pathOptions).Gcode;
    foreach (var path in starPaths.Where(p => p.Enabled)) Check(numberedCode.Contains($"(TRAJECTORY {path.Number})\r\n(PATH {path.Id})"), "G-code trajectory number matches table");
    Check(starPaths.Count(p => !p.Fill) == 2,"Internal contours do not exist as trajectories");
    Check(starPaths.Count(p => p.Enabled && p.Fill) == 2 && starPaths.Count(p => p.Enabled && !p.Fill) == 2,"Two independent fills and two outlines; no duplicate circular pass");
    var inner = star.Regions!.First(r => r.IsHole);
    var outer = star.Regions!.First(r => !r.IsHole);
    Check(!RegionTopology.Contains(outer,new(0,0)) && RegionTopology.Contains(inner,new(0,0)),"Circle hit test selects its own area; star retains a hole");
    var starCode = EmbroideryGenerator.Generate(star,pathOptions);
    var starPlan = DesignDocument.Parse(starCode.Gcode);
    Check(starPlan.ThreadNumbers.OrderBy(p => p.Key).Select(p => p.Value).SequenceEqual(new[] {3,1,2}),"Requested star/circle scheme uses three spools with two changes");
    var circleWorld = starCode.Artwork.Regions!.First(r => r.IsHole);
    var circleInterior = new NetTopologySuite.Geometries.GeometryFactory().CreatePolygon(circleWorld.Rings[0].Points.Select(p => new NetTopologySuite.Geometries.Coordinate(p.X,p.Y)).ToArray()).Buffer(-.002);
    foreach (var segment in starPlan.Segments.Where(p => !p.Jump))
    {
        if (segment.PathId == $"R{outer.Id}:F") Check(!circleInterior.Covers(circleInterior.Factory.CreatePoint(new NetTopologySuite.Geometries.Coordinate((segment.From.X+segment.To.X)/2,(segment.From.Y+segment.To.Y)/2))),"Star fill does not over-stitch circle interior");
        if (segment.PathId == $"R{inner.Id}:F") Check(starPlan.ThreadNumbers[segment.Thread] == 1,"Circle fill assigned spool 1");
    }
    var outerPath = starPaths.First(p => p.RegionId == outer.Id && !p.Fill && p.Enabled);
    var custom = star with { TrajectoryThreads = new Dictionary<string,int> { [outerPath.Id] = 2 } };
    Check(TrajectoryPlanner.Build(custom,pathOptions).First(p => p.Id == outerPath.Id).ThreadNumber == 2,"Per-outline spool override honored");
    var movedCustom = EmbroideryGenerator.Transform(custom,pathOptions with { Scale=1.5,Rotation=30,X=5 });
    Check(TrajectoryPlanner.Build(movedCustom,pathOptions).First(p => p.Id == outerPath.Id).ThreadNumber == 2,"Per-outline assignment survives transforms");
    var triple = RegionTopology.Repair(new([Box(0,0,20,20),Box(3,3,17,17),Box(6,6,14,14)],[],"mm"),includeHoles:true);
    Check(triple.Regions!.Count == 3 && TrajectoryPlanner.Build(triple,pathOptions).Count(p => !p.Fill && p.Enabled) == 3,"Nested islands keep one pass per closed boundary");
    if (args.Length > 2)
    {
        await File.WriteAllTextAsync(Path.Combine(Path.GetDirectoryName(args[2])!,"star-three-threads.ngc"),starCode.Gcode);
        var nestedMini = EmbroideryGenerator.Generate(star,pathOptions with { Scale=.1, StitchLength=1, MinimumStitch=.1, RowSpacing=.3 });
        await File.WriteAllTextAsync(Path.Combine(Path.GetDirectoryName(args[2])!,"nested-mini.ngc"),nestedMini.Gcode);
    }
    var fillPolygons = regionGenerated.Artwork.Regions!.ToDictionary(r => r.Id, r => polyFactory.CreatePolygon(
        polyFactory.CreateLinearRing(r.Rings[0].Points.Select(p => new NetTopologySuite.Geometries.Coordinate(p.X,p.Y)).ToArray()),
        r.Rings.Skip(1).Select(h => polyFactory.CreateLinearRing(h.Points.Select(p => new NetTopologySuite.Geometries.Coordinate(p.X,p.Y)).ToArray())).ToArray()).Buffer(.002));
    var fillLines = new Dictionary<int,int>(); int activeRegion = 0; bool inFill = false;
    for (int i = 0; i < plan.Lines.Length; i++)
    {
        var match = System.Text.RegularExpressions.Regex.Match(plan.Lines[i], @"^\(Region (\d+) (fill|outline)\)$");
        if (match.Success) { activeRegion = int.Parse(match.Groups[1].Value); inFill = match.Groups[2].Value == "fill"; }
        if (inFill) fillLines[i] = activeRegion;
    }
    foreach (var segment in plan.Segments.Where(s => !s.Jump && fillLines.ContainsKey(s.Line)))
        foreach (var fraction in new[] { .25, .5, .75 })
        {
            var point = polyFactory.CreatePoint(new NetTopologySuite.Geometries.Coordinate(
                segment.From.X + (segment.To.X-segment.From.X)*fraction, segment.From.Y+(segment.To.Y-segment.From.Y)*fraction));
            Check(fillPolygons[fillLines[segment.Line]].Covers(point), "Fill stitches remain inside their assigned region");
        }
    if (args.Length > 2)
    {
        await File.WriteAllTextAsync(args[2],regionGenerated.Gcode);
        var mini = RegionTopology.Repair(new([Box(0,0,2,2),Box(3,0,5,2),Box(6,0,8,2)],[],"mm"));
        mini = mini with { Regions = mini.Regions!.Select((r,i) => r with { Style = new(i < 2 ? 0xff0000 : 0x00bb00,0x111111,Fill:true,Outline:true) }).ToList() };
        var miniResult = EmbroideryGenerator.Generate(mini,new(Mode:EmbroideryMode.Tatami, RowSpacing:1, StitchLength:1));
        await File.WriteAllTextAsync(Path.Combine(Path.GetDirectoryName(args[2])!,"regions-mini.ngc"),miniResult.Gcode);
    }
    Console.WriteLine($"Regions: 15 colors1 faces; disjoint interiors, holes, overlaps, self intersections, duplicate edges, styles, transforms, length bound and M6 passed; {regionGenerated.StitchCount} stitches");
}
