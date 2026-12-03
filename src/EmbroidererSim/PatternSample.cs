using EmbroidererSim.Core;

namespace EmbroidererSim;

internal sealed class PatternSample : Control
{
    private IReadOnlyList<StitchSegment> stitches = [];
    public PatternSample() { DoubleBuffered = true; Size = new(290,100); BackColor = Color.White; }
    public void UpdatePattern(TatamiPattern pattern, int seed)
    {
        var box = new VectorContour([new(0,0),new(24,0),new(24,6),new(0,6),new(0,0)],"sample",true);
        var result = TatamiFill.Generate(new([box],[],"mm"),new(Mode:EmbroideryMode.Tatami, Pattern:pattern, Seed:seed,
            FillAngle:0, RowSpacing:.5, StitchLength:3, MinimumStitch:.5));
        stitches = DesignDocument.Parse(result.Gcode).Segments.Where(s => !s.Jump).ToArray(); Invalidate();
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var scale = Math.Min((Width-16)/24f,(Height-16)/6f);
        PointF Map(PointMm p) => new(8+(float)p.X*scale,Height-8-(float)p.Y*scale);
        using var thread = new Pen(Color.FromArgb(205,221,216));
        foreach (var s in stitches)
        {
            e.Graphics.DrawLine(thread,Map(s.From),Map(s.To));
            var q = Map(s.To); e.Graphics.FillEllipse(Brushes.DarkSlateGray,q.X-2,q.Y-2,4,4);
        }
    }
}
