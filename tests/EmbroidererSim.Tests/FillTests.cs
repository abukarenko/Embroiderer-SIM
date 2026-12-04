using EmbroidererSim.Core;

internal static class FillTests
{
    public static void Run()
    {
        static void Check(bool value, string message) { if (!value) throw new Exception("Tatami: " + message); }
        static VectorContour Ring(params PointMm[] p) => new(p, "fill", true);
        static VectorContour Box(double x, double y, double w, double h) => Ring(new(x,y),new(x+w,y),new(x+w,y+h),new(x,y+h),new(x,y));
        static ImportOptions Options(double angle = 0) => new(Anchor: ImportAnchor.DrawingOrigin, Mode: EmbroideryMode.Tatami, StitchLength: 3, FillAngle: angle);
        static ImportResult Fill(VectorContour[] contours, ImportOptions? options = null) => EmbroideryGenerator.Generate(new(contours, [], "mm"), options ?? Options());
        static List<StitchSegment> Stitches(ImportResult result) => DesignDocument.Parse(result.Gcode).Segments.Where(s => !s.Jump).ToList();
        static bool Inside(PointMm p, VectorContour ring)
        {
            var inside = false;
            for (var i = 1; i < ring.Points.Count; i++)
            {
                var a=ring.Points[i-1];var b=ring.Points[i];
                if ((a.Y>p.Y)!=(b.Y>p.Y) && p.X<a.X+(p.Y-a.Y)*(b.X-a.X)/(b.Y-a.Y)) inside=!inside;
            }
            return inside;
        }
        static double BoundaryDistance(PointMm p, VectorContour ring)
        {
            var result=double.MaxValue;
            for(var i=1;i<ring.Points.Count;i++)
            {
                var a=ring.Points[i-1];var b=ring.Points[i];var dx=b.X-a.X;var dy=b.Y-a.Y;
                var t=Math.Clamp(((p.X-a.X)*dx+(p.Y-a.Y)*dy)/(dx*dx+dy*dy),0,1);
                result=Math.Min(result,p.DistanceTo(new(a.X+t*dx,a.Y+t*dy)));
            }
            return result;
        }
        static void Coverage(ImportResult result, VectorContour[] rings, double maximum)
        {
            foreach(var s in Stitches(result))
            {
                if(s.From.DistanceTo(s.To)>maximum+1e-8) throw new Exception("Tatami: rounded stitch exceeds maximum");
                for(var i=0;i<=10;i++)
                {
                    var p=new PointMm(s.From.X+(s.To.X-s.From.X)*i/10,s.From.Y+(s.To.Y-s.From.Y)*i/10);
                    if(rings.Min(r=>BoundaryDistance(p,r))<.002) continue;
                    if(rings.Count(r=>Inside(p,r))%2!=1) throw new Exception($"Tatami: stitch crosses exterior/hole at {p}");
                }
            }
        }
        static void Reject(VectorContour[] input, ImportOptions? options=null)
        { try { Fill(input,options); } catch(ArgumentException) { return; } throw new Exception("Tatami accepted invalid geometry/options"); }
        var box=Box(0,0,12,8);
        var basic=Fill([box]);
        Check(basic.StitchCount==Stitches(basic).Count && basic.StitchCount>80,"count agrees with G-code");
        Check(basic.ContourCount==1 && !basic.Gcode.Contains("M8"),"rectangle connects rows without trims");
        Coverage(basic,[box],3);
        var hole=Box(4,2,4,4);
        var blocked = Fill([box,hole]);
        Coverage(blocked,[box,hole],3);
        Check(blocked.ContourCount == 4, "hole separates lower, left, right and upper fill blocks");
        var blockStitches = Stitches(blocked);
        double horizontal = blockStitches.Where(s => Math.Abs(s.From.Y-s.To.Y)<1e-6).Sum(s => s.From.DistanceTo(s.To));
        Check(Math.Abs(horizontal-200)<.01, "each scan interval sewn exactly once, no lost or duplicated rows");
        double holeTravel = blockStitches.Where(s => BoundaryDistance(s.From,hole)<.002 && BoundaryDistance(s.To,hole)<.002).Sum(s => s.From.DistanceTo(s.To));
        Check(holeTravel <= 16, "hole boundary is not retraced for every row");
        Check(blocked.Gcode.Split('\n').Count(l => l.Trim()=="M8") == 3, "trim only between fill blocks");
        var dense = Fill([box,hole],Options() with {RowSpacing=.1});
        Check(dense.ContourCount == 4, "block count does not grow with row density");
        var circle = Ring(Enumerable.Range(0,97).Select(i => new PointMm(6+2*Math.Cos(i*2*Math.PI/96),4+2*Math.Sin(i*2*Math.PI/96))).ToArray());
        foreach (var angle in new[] {0d,37d,90d,135d})
        {
            var roundHole = Fill([box,circle],Options(angle));
            Coverage(roundHole,[box,circle],3);
            Check(roundHole.ContourCount <= 6, "round hole uses blocks, not a jump or boundary loop per row");
        }
        var secondHole = Box(8,2,2,4);
        var multiple = Fill([box,Box(2,2,2,4),secondHole]);
        Coverage(multiple,[box,Box(2,2,2,4),secondHole],3);
        Check(multiple.ContourCount == 5,"two holes produce three independent middle blocks");
        Coverage(Fill([box,hole],Options(37)),[box,hole],3);
        var island=Box(5,3,2,2);
        Coverage(Fill([box,hole,island]),[box,hole,island],3);
        var concave=Ring(new(0,0),new(10,0),new(10,3),new(3,3),new(3,10),new(0,10),new(0,0));
        Coverage(Fill([concave],Options(45)),[concave],3);
        var far=Box(30,0,2,2);var separated=Fill([box,far]);
        Check(separated.Gcode.Contains("M8") && separated.ContourCount>1,"disconnected sections jump and trim");
        Check(!Fill([box,far],Options() with {TrimBetween=false}).Gcode.Contains("M8"),"trim optional");
        var tiny=Box(30,1.01,.2,.02);var tinyResult=Fill([box,tiny]);
        Check(Stitches(tinyResult).Any(s=>s.To.X>29),"tiny island gets a row");
        Check(tinyResult.Artwork.Warnings.Any(s=>s.Contains("короче")),"unavoidable short stitch warning");
        string NeedlePoints(ImportResult result) => string.Join(";",Stitches(result).Select(s => s.To));
        var different=new HashSet<string>();
        foreach(var pattern in Enum.GetValues<TatamiPattern>())
        { var result=Fill([box],Options() with {Pattern=pattern});different.Add(NeedlePoints(result));Coverage(result,[box],3); }
        Check(different.Count==4,"four patterns produce different penetrations");
        Check(NeedlePoints(Fill([box],Options() with {Pattern=TatamiPattern.Irregular,Seed=7}))==NeedlePoints(Fill([box],Options() with {Pattern=TatamiPattern.Irregular,Seed=7})),"seed deterministic");
        Check(NeedlePoints(Fill([box],Options() with {Pattern=TatamiPattern.Irregular,Seed=7}))!=NeedlePoints(Fill([box],Options() with {Pattern=TatamiPattern.Irregular,Seed=8})),"seed changes pattern");
        var under=Fill([box,hole],Options(12) with {Underlay=true,OutlineAfter=true});
        Coverage(under,[box,hole],3);Check(under.StitchCount>Fill([box,hole],Options(12)).StitchCount,"underlay and outline added");
        var open=new VectorContour([new(20,0),new(22,0)],"open",false);
        Check(Fill([box,open]).Artwork.Warnings.Any(w=>w.Contains("Открытые")),"open lines retained separately");
        Reject([open]);
        Reject([Ring(new(0,0),new(4,4),new(0,4),new(4,0),new(0,0))]);
        Reject([box,Box(10,1,5,5)]);
        Reject([box,Box(12,1,2,2)]);
        Reject([Ring(new(0,0),new(4,0),new(2,0),new(2,2),new(0,0))]);
        Reject([box],Options() with {RowSpacing=0});Reject([box],Options() with {MinimumStitch=4});
        Reject([box],Options() with {FillAngle=double.NaN});Reject([box],Options() with {StitchLength=.05});
        var transformed=Options(33) with {Scale=2,Rotation=17,MirrorX=true,X=11,Y=-8};
        var transformedInput=new VectorArtwork([box,hole],[],"mm");
        var transformedGeometry=EmbroideryGenerator.Transform(transformedInput,transformed);
        Coverage(EmbroideryGenerator.Generate(transformedInput,transformed),transformedGeometry.Contours.ToArray(),3);
        var reversed=new VectorContour(box.Points.Reverse().ToArray(),"different",true);
        Check(Fill([reversed,hole]).StitchCount==Fill([box,hole]).StitchCount,"winding and layers do not change hole parity");
        var rng=new Random(42);
        for(var i=0;i<32;i++)
        {
            var outer=Box(-3,-2,8+rng.NextDouble()*10,7+rng.NextDouble()*8);var inner=Box(0,0,2,2);
            var max=.1+rng.NextDouble()*5;
            var opts=Options(rng.NextDouble()*360) with {Pattern=(TatamiPattern)(i%4),StitchLength=max,MinimumStitch=Math.Min(.5,max),RowSpacing=.2+rng.NextDouble()};
            Coverage(Fill([outer,inner],opts),[outer,inner],max);
        }
        Console.WriteLine("Tatami: topology, 4 patterns, length limits, routing, layers, underlay, transforms and 32 randomized cases passed");
    }
}
