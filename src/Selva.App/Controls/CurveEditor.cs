using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Selva.Core.Control;

namespace Selva.App.Controls;

/// <summary>
/// Temperature → duty curve. Drag a point to move it, double-click empty space to add one,
/// right-click a point to remove it. Shows the live source temperature and the duty applied.
/// </summary>
public sealed class CurveEditor : Control
{
    public static readonly StyledProperty<FanCurve?> CurveProperty = AvaloniaProperty.Register<CurveEditor, FanCurve?>(nameof(Curve));
    public static readonly StyledProperty<int> VersionProperty = AvaloniaProperty.Register<CurveEditor, int>(nameof(Version));
    public static readonly StyledProperty<double?> TemperatureProperty = AvaloniaProperty.Register<CurveEditor, double?>(nameof(Temperature));
    public static readonly StyledProperty<double?> DutyProperty = AvaloniaProperty.Register<CurveEditor, double?>(nameof(Duty));
    public static readonly StyledProperty<double> MinDutyProperty = AvaloniaProperty.Register<CurveEditor, double>(nameof(MinDuty));
    public static readonly StyledProperty<bool> IsLockedProperty = AvaloniaProperty.Register<CurveEditor, bool>(nameof(IsLocked));

    public FanCurve? Curve { get => GetValue(CurveProperty); set => SetValue(CurveProperty, value); }
    public int Version { get => GetValue(VersionProperty); set => SetValue(VersionProperty, value); }
    public double? Temperature { get => GetValue(TemperatureProperty); set => SetValue(TemperatureProperty, value); }
    public double? Duty { get => GetValue(DutyProperty); set => SetValue(DutyProperty, value); }
    public double MinDuty { get => GetValue(MinDutyProperty); set => SetValue(MinDutyProperty, value); }
    public bool IsLocked { get => GetValue(IsLockedProperty); set => SetValue(IsLockedProperty, value); }

    /// <summary>Raised after the user changed the curve.</summary>
    public event EventHandler? Edited;

    const double L = 46, R = 16, T = 16, B = 34, TMin = 20, TMax = 100;
    int _drag = -1, _hover = -1;
    readonly Typeface _font = new("avares://SelvaTermica/Assets/Fonts#Inter");

    static CurveEditor() => AffectsRender<CurveEditor>(CurveProperty, VersionProperty, TemperatureProperty, DutyProperty, MinDutyProperty, IsLockedProperty);

    public CurveEditor() { ClipToBounds = true; Cursor = new Cursor(StandardCursorType.Cross); Palette.Changed += InvalidateVisual; }

    double X(double t) => L + (t - TMin) / (TMax - TMin) * (Bounds.Width - L - R);
    double Y(double d) => Bounds.Height - B - d / 100 * (Bounds.Height - T - B);
    double TempAt(double x) => TMin + (x - L) / (Bounds.Width - L - R) * (TMax - TMin);
    double DutyAt(double y) => (Bounds.Height - B - y) / (Bounds.Height - T - B) * 100;

    public override void Render(DrawingContext ctx)
    {
        var w = Bounds.Width; var h = Bounds.Height;
        ctx.DrawRectangle(new SolidColorBrush(Color.Parse("#0D0B0A")), new Pen(Palette.B("Linea"), 1), new RoundedRect(new Rect(0, 0, w, h), 10));
        var grid = new Pen(new SolidColorBrush(Colors.White, 0.08), 1);
        var dim = Palette.B("Tenue");
        for (int d = 0; d <= 100; d += 25)
        {
            ctx.DrawLine(grid, new Point(L, Y(d)), new Point(w - R, Y(d)));
            Text(ctx, $"{d} %", L - 6, Y(d), dim, alignRight: true);
        }
        int step = w < 420 ? 20 : 10;
        for (int t = 20; t <= 100; t += step)
        {
            ctx.DrawLine(grid, new Point(X(t), T), new Point(X(t), h - B));
            Text(ctx, $"{t}°", X(t), h - B / 2 + 2, dim, center: true);
        }
        if (MinDuty > 0)
            ctx.DrawLine(new Pen(new SolidColorBrush(Palette.C("Brasa"), 0.5), 1, new DashStyle(new double[] { 4, 4 }, 0)), new Point(L, Y(MinDuty)), new Point(w - R, Y(MinDuty)));

        var c = Curve;
        if (c is null || c.Points.Count == 0) return;
        var pts = c.Points.Select(p => new Point(X(Math.Clamp(p.T, TMin, TMax)), Y(p.D))).ToList();
        var first = new Point(X(TMin), Y(c.Points[0].D)); var last = new Point(X(TMax), Y(c.Points[^1].D));

        var area = new StreamGeometry();
        using (var g = area.Open())
        {
            g.BeginFigure(new Point(first.X, Y(0)), true);
            g.LineTo(first); foreach (var p in pts) g.LineTo(p); g.LineTo(last); g.LineTo(new Point(last.X, Y(0)));
            g.EndFigure(true);
        }
        ctx.DrawGeometry(new SolidColorBrush(Palette.C("Coigue"), IsLocked ? 0.25 : 0.5), null, area);
        var line = new StreamGeometry();
        using (var g = line.Open())
        {
            g.BeginFigure(first, false);
            foreach (var p in pts) g.LineTo(p);
            g.LineTo(last);
            g.EndFigure(false);
        }
        ctx.DrawGeometry(null, new Pen(IsLocked ? dim : Palette.B("Helecho"), 2.5), line);

        if (Temperature is { } temp)
        {
            var tc = new SolidColorBrush(Palette.TempColor(temp));
            var x = X(Math.Clamp(temp, TMin, TMax));
            ctx.DrawLine(new Pen(tc, 1.5, new DashStyle(new double[] { 4, 4 }, 0)), new Point(x, T), new Point(x, h - B));
            var dy = Y(Duty ?? c.Evaluate(temp));
            ctx.DrawEllipse(tc, null, new Point(x, dy), 6, 6);
            Text(ctx, $"{temp:0} °C → {(Duty ?? c.Evaluate(temp)):0} %", Math.Min(x + 10, w - R - 120), T + 10, Palette.B("Texto"));
        }

        if (IsLocked) return;
        for (int i = 0; i < pts.Count; i++)
        {
            bool active = i == _drag || i == _hover;
            ctx.DrawEllipse(new SolidColorBrush(Color.Parse("#110E0D")), new Pen(active ? Palette.B("Brasa") : Palette.B("Liquen"), 2.5), pts[i], active ? 9 : 7, active ? 9 : 7);
        }
        if (_drag >= 0)
        {
            var p = c.Points[_drag];
            Text(ctx, $"{p.T:0} °C · {p.D:0} %", pts[_drag].X, pts[_drag].Y - 18, Palette.B("Brasa"), center: true);
        }
    }

    void Text(DrawingContext ctx, string s, double x, double y, IBrush brush, bool alignRight = false, bool center = false)
    {
        var ft = new FormattedText(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, _font, 12, brush);
        var px = alignRight ? x - ft.Width : center ? x - ft.Width / 2 : x;
        ctx.DrawText(ft, new Point(px, y - ft.Height / 2));
    }

    int HitTest(Point p)
    {
        if (Curve is null) return -1;
        for (int i = 0; i < Curve.Points.Count; i++)
        {
            var q = new Point(X(Curve.Points[i].T), Y(Curve.Points[i].D));
            if (Math.Abs(q.X - p.X) < 12 && Math.Abs(q.Y - p.Y) < 12) return i;
        }
        return -1;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (IsLocked || Curve is null) return;
        var p = e.GetPosition(this);
        var hit = HitTest(p);
        var props = e.GetCurrentPoint(this).Properties;
        if (props.IsRightButtonPressed)
        {
            if (hit >= 0 && Curve.Points.Count > 2) { Curve.Points.RemoveAt(hit); Changed(); }
            return;
        }
        if (hit < 0 && e.ClickCount == 2)
        {
            var t = Math.Round(Math.Clamp(TempAt(p.X), TMin, TMax)); var d = Math.Round(Math.Clamp(DutyAt(p.Y), 0, 100));
            if (Curve.Points.All(x => Math.Abs(x.T - t) >= 1)) { Curve.Points.Add(new CurvePoint(t, d)); Curve.Points.Sort((a, b) => a.T.CompareTo(b.T)); Changed(); }
            return;
        }
        if (hit >= 0) { _drag = hit; e.Pointer.Capture(this); InvalidateVisual(); }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (Curve is null || IsLocked) return;
        var p = e.GetPosition(this);
        if (_drag < 0)
        {
            var h = HitTest(p);
            if (h != _hover) { _hover = h; Cursor = new Cursor(h >= 0 ? StandardCursorType.Hand : StandardCursorType.Cross); InvalidateVisual(); }
            return;
        }
        var pts = Curve.Points;
        double lo = _drag > 0 ? pts[_drag - 1].T + 1 : TMin, hi = _drag < pts.Count - 1 ? pts[_drag + 1].T - 1 : TMax;
        pts[_drag].T = Math.Round(Math.Clamp(TempAt(p.X), lo, hi));
        pts[_drag].D = Math.Round(Math.Clamp(DutyAt(p.Y), 0, 100));
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_drag >= 0) { _drag = -1; e.Pointer.Capture(null); Changed(); }
    }

    protected override void OnPointerExited(PointerEventArgs e) { base.OnPointerExited(e); if (_hover >= 0) { _hover = -1; InvalidateVisual(); } }

    void Changed() { InvalidateVisual(); Edited?.Invoke(this, EventArgs.Empty); }
}
