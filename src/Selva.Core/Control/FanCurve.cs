namespace Selva.Core.Control;

public sealed class CurvePoint
{
    public CurvePoint() { }
    public CurvePoint(double t, double d) { T = t; D = d; }
    /// <summary>Temperature in °C.</summary>
    public double T { get; set; }
    /// <summary>Duty in %.</summary>
    public double D { get; set; }
    public CurvePoint Clone() => new(T, D);
}

/// <summary>Piecewise-linear temperature → duty curve. Flat beyond its ends.</summary>
public sealed class FanCurve
{
    public List<CurvePoint> Points { get; set; } = new();

    public FanCurve() { }
    public FanCurve(params (double t, double d)[] pts) => Points = pts.Select(p => new CurvePoint(p.t, p.d)).ToList();

    public FanCurve Clone() => new() { Points = Points.Select(p => p.Clone()).ToList() };

    public double Evaluate(double temp)
    {
        var p = Points;
        if (p.Count == 0) return 100;
        if (double.IsNaN(temp)) return 100;
        if (temp <= p[0].T) return p[0].D;
        for (int i = 1; i < p.Count; i++)
        {
            if (temp <= p[i].T)
            {
                var a = p[i - 1]; var b = p[i];
                var span = b.T - a.T;
                return span <= 0 ? b.D : a.D + (b.D - a.D) * (temp - a.T) / span;
            }
        }
        return p[^1].D;
    }

    /// <summary>Sorts points, clamps them to sane ranges and removes duplicate temperatures.</summary>
    public FanCurve Normalize()
    {
        var pts = Points
            .Where(x => !double.IsNaN(x.T) && !double.IsNaN(x.D))
            .Select(x => new CurvePoint(Math.Clamp(Math.Round(x.T, 1), 0, 115), Math.Clamp(Math.Round(x.D, 1), 0, 100)))
            .OrderBy(x => x.T)
            .GroupBy(x => x.T).Select(g => g.Last())
            .ToList();
        if (pts.Count == 0) pts.Add(new CurvePoint(0, 100));
        Points = pts;
        return this;
    }

    public static class Presets
    {
        public static FanCurve Silent() => new((30, 20), (50, 28), (65, 45), (78, 75), (88, 100));
        public static FanCurve Balanced() => new((30, 25), (50, 35), (65, 55), (80, 85), (90, 100));
        public static FanCurve Performance() => new((30, 40), (45, 50), (60, 70), (72, 90), (82, 100));
        public static FanCurve GpuBalanced() => new((30, 30), (55, 35), (65, 50), (75, 70), (85, 100));
        public static FanCurve Case() => new((30, 30), (50, 38), (65, 55), (78, 80), (88, 100));
    }
}
