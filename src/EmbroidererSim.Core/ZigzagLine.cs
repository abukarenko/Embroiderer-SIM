namespace EmbroidererSim.Core;

public static class ZigzagLine
{
    // Density is complete left-right-left cycles per finished millimetre.
    public static IReadOnlyList<PointMm> Generate(IReadOnlyList<PointMm> source, double width, double maximum, double density = 1.25)
    {
        if (!double.IsFinite(width) || width < 0 || width > 10) throw new ArgumentException("Ширина линии должна быть от 0 до 10 мм");
        if (width == 0) return EmbroideryGenerator.Resample(source,maximum);
        if (!double.IsFinite(maximum) || maximum < .1 || maximum > 20) throw new ArgumentException("Длина стежка должна быть от 0,1 до 20 мм");
        if (!double.IsFinite(density) || density < .1 || density > 10) throw new ArgumentException("Плотность зигзага должна быть от 0,1 до 10 зигзагов/мм");
        var points = new List<PointMm>();
        foreach (var p in source) if (points.Count == 0 || points[^1].DistanceTo(p)>1e-9) points.Add(p);
        if (points.Count < 2) return points;
        bool closed = points.Count > 2 && points[0].DistanceTo(points[^1]) < 1e-9;
        var distances = new double[points.Count];
        for (int i=1;i<points.Count;i++) distances[i]=distances[i-1]+points[i-1].DistanceTo(points[i]);
        int count = (int)Math.Min(500001,Math.Ceiling(distances[^1]*2*density));
        if (count>500000) throw new ArgumentException("Больше 500 000 стежков в линии");
        // Keep real corners, without making DXF curve tessellation dictate stitch density.
        var corners = Enumerable.Range(1,points.Count-2).Where(i =>
        {
            var a=points[i-1]; var b=points[i]; var c=points[i+1];
            double dot=((b.X-a.X)*(c.X-b.X)+(b.Y-a.Y)*(c.Y-b.Y))/(a.DistanceTo(b)*b.DistanceTo(c));
            return dot < Math.Cos(Math.PI/6);
        }).Select(i=>distances[i]);
        var stations = Enumerable.Range(0,count+1).Select(i=>distances[^1]*i/count).Concat(corners).Distinct().Order().ToList();
        if (closed && (stations.Count-1)%2 != 0)
        {
            int gap = Enumerable.Range(1,stations.Count-1).MaxBy(i=>stations[i]-stations[i-1]);
            stations.Insert(gap,(stations[gap-1]+stations[gap])/2);
        }
        var result = new List<PointMm>(); int edge=1, side=1;
        foreach (double distance in stations)
        {
            while (edge<points.Count-1 && distances[edge]<distance-1e-9) edge++;
            var a=points[edge-1]; var b=points[edge]; double length=a.DistanceTo(b);
            double nx=-(b.Y-a.Y)/length, ny=(b.X-a.X)/length;
            if (Math.Abs(distance-distances[edge])<1e-9 && edge<points.Count-1)
            {
                var c=points[edge+1]; double next=b.DistanceTo(c);
                double x=nx-(c.Y-b.Y)/next, y=ny+(c.X-b.X)/next, norm=Math.Sqrt(x*x+y*y);
                if (norm>1e-6) { nx=x/norm; ny=y/norm; }
            }
            if (closed && (distance < 1e-9 || Math.Abs(distance-distances[^1])<1e-9))
            {
                var first=points[1]; var last=points[^2]; var origin=points[0];
                double begin=origin.DistanceTo(first), end=last.DistanceTo(origin);
                double x=-(first.Y-origin.Y)/begin-(origin.Y-last.Y)/end;
                double y=(first.X-origin.X)/begin+(origin.X-last.X)/end;
                double norm=Math.Sqrt(x*x+y*y);
                if (norm>1e-6) { nx=x/norm; ny=y/norm; }
            }
            double fraction=(distance-distances[edge-1])/length;
            var target=new PointMm(a.X+(b.X-a.X)*fraction+nx*width*.5*side,a.Y+(b.Y-a.Y)*fraction+ny*width*.5*side);
            side=-side;
            if (result.Count==0) { result.Add(target); continue; }
            var start=result[^1]; int subdivisions=(int)Math.Ceiling(start.DistanceTo(target)/(maximum-.002));
            if (result.Count+subdivisions>500000) throw new ArgumentException("Больше 500 000 стежков в линии");
            for (int i=1;i<=subdivisions;i++) result.Add(new(start.X+(target.X-start.X)*i/subdivisions,start.Y+(target.Y-start.Y)*i/subdivisions));
        }
        return result;
    }
}
