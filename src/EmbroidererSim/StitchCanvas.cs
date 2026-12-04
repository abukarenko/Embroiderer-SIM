using System.Drawing.Drawing2D;
using System.ComponentModel;
using System.Drawing.Imaging;
using EmbroidererSim.Core;

namespace EmbroidererSim;

internal sealed class StitchCanvas : Control
{
    public static readonly Color[] Threads = [Color.FromArgb(18, 137, 136), Color.FromArgb(220, 104, 75), Color.FromArgb(116, 111, 191), Color.FromArgb(201, 155, 48), Color.FromArgb(66, 143, 91), Color.FromArgb(199, 99, 148)];
    public DesignDocument Document { get; private set; } = DesignDocument.Parse("");
    public List<StitchSegment> Executed { get; } = [];
    public List<PointMm> Cuts { get; } = [];
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public PointMm Position { get; set; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public StitchSegment? InspectionSegment { get; set; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool ShowJumps { get; set; } = true;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool ShowPlan { get; set; } = true;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool ShowPreview { get; set; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool NeedleDown { get; set; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int ActiveLine { get; set; } = -1;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public VectorArtwork? RegionArtwork { get; set; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int SelectedRegion { get; set; } = -1;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string? SelectedPathId { get; set; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public IReadOnlyList<PointMm>? SelectedBoundary { get; set; }
    public event Action<int, Point>? RegionRightClicked;
    public event Action<int>? RegionClicked;
    private Color ThreadColor(int thread) => Document.ThreadColors.TryGetValue(thread, out var rgb) ? Color.FromArgb(unchecked((int)0xff000000) | rgb) : Threads[thread % Threads.Length];
    public event Action<string>? PointerChanged;
    public event Action<PointMm>? ArtworkDragged;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool MoveArtwork { get; set; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public double ShortStitchThreshold { get; set; }
    private Bitmap? planLayer, executionLayer;
    private (Size Size,double Scale,PointF Center,DesignDocument Document,bool Jumps,bool Preview)? planKey;
    private (Size Size,double Scale,PointF Center,DesignDocument Document,string? Selection,double Short)? executionKey;
    private int cachedExecutionCount;
    internal int RenderedPlanSegments { get; private set; }
    internal int RenderedExecutionSegments { get; private set; }
    private double scale = 12;
    private PointF center;
    private Point mouse, mouseDown;
    private bool moved;
    private bool dragging;
    private bool initialFit;
    private bool dragArtwork;

    public StitchCanvas()
    {
        DoubleBuffered = true; BackColor = Color.FromArgb(248, 249, 246); Dock = DockStyle.Fill;
        SetStyle(ControlStyles.ResizeRedraw, true);
        MouseWheel += (_, e) =>
        {
            var before = World(e.Location);
            scale = Math.Clamp(scale * (e.Delta > 0 ? 1.18 : 1 / 1.18), 0.1, 2000);
            var after = ScreenPoint(before);
            center = new(center.X + e.X - after.X, center.Y + e.Y - after.Y);
            Invalidate();
        };
        MouseDown += (_, e) => { Focus(); if (e.Button is MouseButtons.Left or MouseButtons.Middle) { mouse = mouseDown = e.Location; moved = false; dragging = true; dragArtwork = MoveArtwork && e.Button == MouseButtons.Left; Capture = true; Cursor = Cursors.SizeAll; } };
        MouseClick += (_, e) =>
        {
            if (e.Button is not (MouseButtons.Right or MouseButtons.Left) || e.Button == MouseButtons.Left && moved || RegionArtwork?.Regions is null) return;
            var point = World(e.Location);
            var region = RegionArtwork.Regions.FirstOrDefault(r => RegionTopology.Contains(r, point));
            if (region is not null) { SelectedRegion = region.Id; Invalidate(); if (e.Button == MouseButtons.Right) RegionRightClicked?.Invoke(region.Id, e.Location); else RegionClicked?.Invoke(region.Id); }
        };
        MouseUp += (_, _) => { dragging = false; Capture = false; Cursor = Cursors.Default; };
        MouseMove += (_, e) =>
        {
            if (dragging && (moved || Math.Abs(e.X-mouseDown.X) + Math.Abs(e.Y-mouseDown.Y) > 4))
            {
                moved = true;
                if (dragArtwork) ArtworkDragged?.Invoke(new((e.X - mouse.X) / scale, (mouse.Y - e.Y) / scale));
                else center = new(center.X + e.X - mouse.X, center.Y + e.Y - mouse.Y);
                mouse = e.Location; Invalidate();
            }
            var p = World(e.Location); PointerChanged?.Invoke($"Курсор  X {p.X:F2}   Y {p.Y:F2} мм");
        };
        DoubleClick += (_, _) => Fit();
    }

    public void SetDocument(DesignDocument document, bool fit = true)
    { Document = document; InspectionSegment = null; ClearExecution(); planKey = null; Position = new(); if (fit) Fit(); else Invalidate(); }

    public void Fit()
    {
        if (ClientSize.Width < 10) return;
        double width = Math.Max(16, Document.Width), height = Math.Max(16, Document.Height);
        scale = Math.Clamp(Math.Min((ClientSize.Width - 120) / width, (ClientSize.Height - 120) / height), 0.1, 2000);
        center = new((float)(ClientSize.Width / 2.0 - (Document.MinX + Document.MaxX) * 0.5 * scale),
                     (float)(ClientSize.Height / 2.0 + (Document.MinY + Document.MaxY) * 0.5 * scale));
        initialFit = true; Invalidate();
    }

    protected override void OnResize(EventArgs e)
    { base.OnResize(e); if (!initialFit || Executed.Count == 0) Fit(); }
    private PointMm World(Point p) => new((p.X - center.X) / scale, (center.Y - p.Y) / scale);
    private PointF ScreenPoint(PointMm p) => new((float)(center.X + p.X * scale), (float)(center.Y - p.Y * scale));

    public void ClearExecution()
    { Executed.Clear(); Cuts.Clear(); executionKey = null; cachedExecutionCount = 0; }

    private bool OnScreen(PointF a,PointF b) => Math.Max(a.X,b.X) >= -5 && Math.Min(a.X,b.X) <= Width+5 && Math.Max(a.Y,b.Y) >= -5 && Math.Min(a.Y,b.Y) <= Height+5;

    private void EnsurePlanLayer()
    {
        var key = (ClientSize,scale,center,Document,ShowJumps,ShowPreview);
        if (planKey == key && planLayer is not null) return;
        if (planLayer?.Size != ClientSize) { planLayer?.Dispose(); planLayer = new Bitmap(Math.Max(1,Width),Math.Max(1,Height),PixelFormat.Format32bppPArgb); }
        using var graphics = Graphics.FromImage(planLayer!); graphics.Clear(Color.Transparent); graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var pens = new Dictionary<int,Pen>();
        try
        {
            foreach (var segment in Document.Segments)
            {
                if (segment.Jump && !ShowJumps) continue;
                var a = ScreenPoint(segment.From); var b = ScreenPoint(segment.To); if (!OnScreen(a,b)) continue;
                var color = segment.Jump ? Color.FromArgb(140,148,148,138) : Color.FromArgb(ShowPreview ? 255 : 70,ThreadColor(segment.Thread));
                if (!pens.TryGetValue(color.ToArgb(),out var pen))
                { pens[color.ToArgb()] = pen = new Pen(color,1.1f); if (segment.Jump) pen.DashStyle = DashStyle.Dash; }
                graphics.DrawLine(pen,a,b); RenderedPlanSegments++;
            }
        }
        finally { foreach (var pen in pens.Values) pen.Dispose(); }
        planKey = key;
    }

    private void EnsureExecutionLayer()
    {
        var key = (ClientSize,scale,center,Document,SelectedPathId,ShortStitchThreshold);
        bool rebuild = executionKey != key || cachedExecutionCount > Executed.Count;
        if (executionLayer?.Size != ClientSize)
        { executionLayer?.Dispose(); executionLayer = new Bitmap(Math.Max(1,Width),Math.Max(1,Height),PixelFormat.Format32bppPArgb); rebuild = true; }
        if (!rebuild && cachedExecutionCount == Executed.Count) return;
        using var graphics = Graphics.FromImage(executionLayer!); graphics.SmoothingMode = SmoothingMode.AntiAlias;
        if (rebuild) { graphics.Clear(Color.Transparent); cachedExecutionCount = 0; }
        var inks = new Dictionary<(int,bool),(Pen Pen,SolidBrush Brush)>();
        try
        {
            for (int i=cachedExecutionCount; i<Executed.Count; i++)
            {
                var segment = Executed[i]; var a = ScreenPoint(segment.From); var b = ScreenPoint(segment.To); if (!OnScreen(a,b)) continue;
                bool selected = SelectedPathId is not null && segment.PathId == SelectedPathId;
                var color = selected ? Color.DodgerBlue : ShortStitchThreshold > 0 && segment.From.DistanceTo(segment.To) < ShortStitchThreshold ? Color.DarkOrange : ThreadColor(segment.Thread);
                var inkKey = (color.ToArgb(),selected);
                if (!inks.TryGetValue(inkKey,out var ink))
                    inks[inkKey] = ink = (new Pen(color,selected ? 3.2f : 2.2f) { StartCap = LineCap.Round,EndCap = LineCap.Round },new SolidBrush(color));
                graphics.DrawLine(ink.Pen,a,b);
                if (scale >= 6) graphics.FillEllipse(ink.Brush,b.X-2.1f,b.Y-2.1f,4.2f,4.2f);
                RenderedExecutionSegments++;
            }
        }
        finally { foreach (var ink in inks.Values) { ink.Pen.Dispose(); ink.Brush.Dispose(); } }
        executionKey = key; cachedExecutionCount = Executed.Count;
    }

    protected override void Dispose(bool disposing)
    { if (disposing) { planLayer?.Dispose(); executionLayer?.Dispose(); } base.Dispose(disposing); }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        PointMm low = World(new(0, Height)), high = World(new(Width, 0));
        var step = Math.Pow(10, Math.Floor(Math.Log10(70 / scale)));
        if (step * scale < 35) step *= 5;
        using var grid = new Pen(Color.FromArgb(226, 231, 226));
        using var axis = new Pen(Color.FromArgb(180, 199, 193), 1.2f);
        using var small = new Font("Segoe UI", 8);
        using var label = new SolidBrush(Color.FromArgb(126, 142, 134));
        for (var x = Math.Ceiling(low.X / step) * step; x <= high.X; x += step)
        {
            var sx = ScreenPoint(new(x, 0)).X;
            g.DrawLine(Math.Abs(x) < 1e-8 ? axis : grid, sx, 0, sx, Height);
            g.DrawString($"{x:0.##}", small, label, sx + 4, Height - 24);
        }
        for (var y = Math.Ceiling(low.Y / step) * step; y <= high.Y; y += step)
        {
            var sy = ScreenPoint(new(0, y)).Y;
            g.DrawLine(Math.Abs(y) < 1e-8 ? axis : grid, 0, sy, Width, sy);
            g.DrawString($"{y:0.##}", small, label, 8, sy + 4);
        }
        // Fixed physical hoop reference, distinct from the fitted design bounds.
        using (var hoop = new Pen(Color.FromArgb(198, 208, 201)) { DashStyle = DashStyle.Dash })
        {
            var a = ScreenPoint(new(-100, 100)); var b = ScreenPoint(new(100, -100));
            g.DrawRectangle(hoop, a.X, a.Y, b.X - a.X, b.Y - a.Y);
        }
        if (RegionArtwork?.Regions is { } regions)
            foreach (var region in regions)
            {
                using var path = new GraphicsPath(FillMode.Alternate);
                foreach (var ring in region.Rings) if (ring.Points.Count >= 3) path.AddPolygon(ring.Points.Select(ScreenPoint).ToArray());
                var rgb = RegionArtwork.Threads is null ? region.Style.FillRgb ?? RegionEmbroidery.DefaultFill : ThreadPalette.Color(RegionArtwork,region.Style.FillThread);
                using var brush = new SolidBrush(Color.FromArgb(region.Style.Fill == false ? 8 : 35, Color.FromArgb(unchecked((int)0xff000000) | rgb)));
                using var edge = new Pen(region.Id == SelectedRegion ? Color.DodgerBlue : Color.FromArgb(unchecked((int)0xff000000) | (RegionArtwork.Threads is null ? region.Style.OutlineRgb ?? RegionEmbroidery.DefaultOutline : ThreadPalette.Color(RegionArtwork,region.Style.OutlineThread))), region.Id == SelectedRegion ? 3 : 1);
                g.FillPath(brush, path); if (region.Rings.Count > 0 && region.Rings[0].Points.Count > 1) g.DrawLines(edge,region.Rings[0].Points.Select(ScreenPoint).ToArray());
            }
        RenderedPlanSegments = RenderedExecutionSegments = 0;
        if (ShowPlan || ShowPreview)
        {
            EnsurePlanLayer(); g.DrawImageUnscaled(planLayer!,0,0);
            using var active = new Pen(Color.FromArgb(140,ThreadColor(0)),2);
            foreach (var segment in Document.SegmentsOnLine(ActiveLine))
                if (!segment.Jump || ShowJumps) g.DrawLine(active,ScreenPoint(segment.From),ScreenPoint(segment.To));
        }
        EnsureExecutionLayer(); g.DrawImageUnscaled(executionLayer!,0,0);
        if (SelectedBoundary is { Count: > 1 })
        {
            using var selected = new Pen(Color.DodgerBlue, 3.5f);
            g.DrawLines(selected, SelectedBoundary.Select(ScreenPoint).ToArray());
            foreach (var endpoint in new[] { SelectedBoundary[0], SelectedBoundary[^1] })
            { var q = ScreenPoint(endpoint); g.FillRectangle(Brushes.DodgerBlue, q.X - 4, q.Y - 4, 8, 8); }
        }
        else if (SelectedRegion >= 0 && RegionArtwork?.Regions?.FirstOrDefault(r => r.Id == SelectedRegion) is { } selectedRegion)
        {
            using var selectedPath = new GraphicsPath(FillMode.Alternate);
            foreach (var ring in selectedRegion.Rings) if (ring.Points.Count >= 3) selectedPath.AddPolygon(ring.Points.Select(ScreenPoint).ToArray());
            using var selectedFill = new SolidBrush(Color.FromArgb(40,Color.DodgerBlue)); g.FillPath(selectedFill,selectedPath);
            using var selected = new Pen(Color.DodgerBlue, 2.5f);
            foreach (var ring in selectedRegion.Rings) g.DrawLines(selected, ring.Points.Select(ScreenPoint).ToArray());
        }
        using (var cutPen = new Pen(Color.FromArgb(211, 104, 77), 1.8f))
            foreach (var cut in Cuts) { var p = ScreenPoint(cut); g.DrawLine(cutPen, p.X - 5, p.Y - 5, p.X + 5, p.Y + 5); g.DrawLine(cutPen, p.X - 5, p.Y + 5, p.X + 5, p.Y - 5); }
        if (InspectionSegment is { } inspected)
        {
            using var halo = new Pen(Color.White, 6);
            using var selectedMove = new Pen(Color.DodgerBlue, 3);
            if (inspected.Jump) selectedMove.DashStyle = DashStyle.Dash;
            g.DrawLine(halo, ScreenPoint(inspected.From), ScreenPoint(inspected.To));
            g.DrawLine(selectedMove, ScreenPoint(inspected.From), ScreenPoint(inspected.To));
        }
        var needle = ScreenPoint(InspectionSegment?.From ?? Position);
        using var cross = new Pen(InspectionSegment is not null ? Color.DodgerBlue : NeedleDown ? Color.FromArgb(214, 103, 74) : Color.FromArgb(23, 115, 112), 1.7f);
        g.DrawLine(cross, needle.X - 18, needle.Y, needle.X + 18, needle.Y);
        g.DrawLine(cross, needle.X, needle.Y - 18, needle.X, needle.Y + 18);
        using (var paper = new SolidBrush(Color.FromArgb(235, BackColor))) g.FillEllipse(paper, needle.X - 7, needle.Y - 7, 14, 14);
        g.DrawEllipse(cross, needle.X - 7, needle.Y - 7, 14, 14);
        using var title = new Font("Segoe UI", 9);
        g.DrawString("X / Y · мм", title, label, 14, 12);
        g.DrawString(MoveArtwork ? "Перетащите рисунок мышью · Средняя кнопка — сдвиг вида · Колесо — масштаб" : RegionArtwork is not null ? "Клик — выбрать область · Перетаскивание — сдвиг вида · Колесо — масштаб" : "Колесо — масштаб   ·   Перетаскивание — сдвиг   ·   Двойной щелчок — вписать", small, label, 14, Height - 45);
        var barMm = Math.Pow(10, Math.Floor(Math.Log10(90 / scale)));
        var barPx = (float)(barMm * scale);
        g.DrawLine(axis, Width - barPx - 25, 25, Width - 25, 25);
        g.DrawString($"{barMm:0.###} мм", small, label, Width - barPx - 25, 30);
    }
}

internal sealed class NeedlePanel : Control
{
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public double Phase { get; set; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Down { get; set; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Motor { get; set; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Lamp { get; set; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Tail { get; set; }
    public NeedlePanel() { DoubleBuffered = true; Height = 180; Dock = DockStyle.Top; BackColor = Color.White; }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e); var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        using var font = new Font("Segoe UI", 9);
        using var text = new SolidBrush(Color.FromArgb(91, 108, 103));
        g.DrawString("ИГЛА И ДАТЧИК", font, text, 14, 12);
        var x = Width * 0.43f;
        using var machine = new SolidBrush(Color.FromArgb(221, 228, 224));
        g.FillRectangle(machine, x - 30, 42, 60, 30);
        var tip = (float)(Motor ? 103 - Math.Cos(Phase * 2 * Math.PI) * 30 : 73);
        using var steel = new Pen(Color.FromArgb(72, 92, 86), 3);
        g.DrawLine(steel, x, 64, x, tip);
        using var thread = new Pen(StitchCanvas.Threads[0], 1.5f);
        g.DrawLine(thread, x - 12, 50, x - 3, tip - 5);
        using var fabric = new Pen(Color.FromArgb(148, 179, 164), 5);
        g.DrawLine(fabric, 22, 123, Width - 22, 123);
        g.DrawString(Down ? "В ткани · IN4 активен" : "Поднята · движение разрешено", font, text, 14, 146);
        using var lamp = new SolidBrush(Lamp ? Color.FromArgb(229, 94, 79) : Color.FromArgb(219, 225, 219));
        g.FillEllipse(lamp, Width - 34, 16, 13, 13);
        if (Tail) g.DrawString("Обрежьте хвостик", font, Brushes.IndianRed, 14, 167);
    }
}
