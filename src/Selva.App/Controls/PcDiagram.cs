using Avalonia.Media.Immutable;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Selva.Core;

namespace Selva.App.Controls;

/// <summary>
/// Side view of the PC, front on the right. Fan slots come from the case spec; installed fans are
/// placed by their position ("front-1", "top-1", "rear-1"), coloured by state and spun at a speed
/// proportional to their rpm. Components are outlined in the colour of their temperature.
/// </summary>
public sealed class PcDiagram : Control
{
    public static readonly StyledProperty<DiagramModel?> ModelProperty = AvaloniaProperty.Register<PcDiagram, DiagramModel?>(nameof(Model));
    public DiagramModel? Model { get => GetValue(ModelProperty); set => SetValue(ModelProperty, value); }

    const double W = 540, H = 440;
    readonly Dictionary<string, double> _angle = new();
    readonly DispatcherTimer _timer;
    DateTime _last = DateTime.UtcNow;
    Typeface _display = new("avares://SelvaTermica/Assets/Fonts#Saira SemiCondensed", FontStyle.Normal, FontWeight.SemiBold);

    static PcDiagram() => AffectsRender<PcDiagram>(ModelProperty);

    public PcDiagram()
    {
        // ~15 fps is enough for spinning blades; every tick wakes the CPU, so fewer is kinder to it.
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(66), DispatcherPriority.Render, (_, _) => Tick());
        Palette.Changed += InvalidateVisual;
    }

    Window? _window;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _window = TopLevel.GetTopLevel(this) as Window;
        if (_window is not null)
        {
            _window.Activated += WindowChanged;
            _window.Deactivated += WindowChanged;
            _window.PropertyChanged += WindowStateChanged;
        }
        UpdateTimer();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_window is not null)
        {
            _window.Activated -= WindowChanged;
            _window.Deactivated -= WindowChanged;
            _window.PropertyChanged -= WindowStateChanged;
            _window = null;
        }
        _timer.Stop();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ModelProperty || change.Property == IsVisibleProperty) UpdateTimer();
    }

    void WindowChanged(object? sender, EventArgs e) => UpdateTimer();
    void WindowStateChanged(object? sender, AvaloniaPropertyChangedEventArgs e) { if (e.Property == Window.WindowStateProperty) UpdateTimer(); }

    /// <summary>
    /// The fans spin only while someone can be watching: animations on, window in front and not
    /// minimised. Otherwise the timer stops altogether, so the app does not keep the CPU out of its
    /// deep idle states (and boosting) while it sits in the background.
    /// </summary>
    void UpdateTimer()
    {
        bool run = Model is { Animate: true } && IsEffectivelyVisible && _window is { IsActive: true } w && w.WindowState != WindowState.Minimized;
        if (run == _timer.IsEnabled) return;
        if (run) { _last = DateTime.UtcNow; _timer.Start(); } else _timer.Stop();
    }

    void Tick()
    {
        var now = DateTime.UtcNow; var dt = Math.Min((now - _last).TotalSeconds, 0.2); _last = now;
        if (Model is not { Animate: true } m || !IsEffectivelyVisible) { UpdateTimer(); return; }
        foreach (var f in m.Fans)
        {
            var rpm = f.Rpm ?? f.Duty * 15;
            _angle[f.Position] = ((_angle.GetValueOrDefault(f.Position) + Math.Min(rpm, 3200) * 0.22 * dt) % 360);
        }
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size available) =>
        new(double.IsInfinity(available.Width) ? W : available.Width, double.IsInfinity(available.Height) ? H : Math.Min(available.Height, available.Width * H / W));

    public override void Render(DrawingContext ctx)
    {
        var m = Model;
        var scale = Math.Min(Bounds.Width / W, Bounds.Height / H);
        if (scale <= 0) return;
        var ox = (Bounds.Width - W * scale) / 2; var oy = (Bounds.Height - H * scale) / 2;
        using var _ = ctx.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(ox, oy));

        var line = new Pen(Palette.B("Linea"), 2);
        var dim = Palette.B("Tenue");
        // Case
        ctx.DrawRectangle(new SolidColorBrush(Color.Parse("#151110")), line, new RoundedRect(new Rect(8, 8, W - 16, H - 16), 16));
        if (m is null) { Label(ctx, "Esperando datos…", W / 2, H / 2, 16, dim); return; }

        // Motherboard with traces
        var mb = new Rect(70, 96, 300, 264);
        ctx.DrawRectangle(Palette.B("Pcb"), null, new RoundedRect(mb, 6));
        var trace = new Pen(new SolidColorBrush(Palette.C("Coigue"), 0.6), 1);
        for (double y = mb.Top + 10; y < mb.Bottom; y += 16)
            for (double x = mb.Left + 10 + (y % 32 == 0 ? 8 : 0); x < mb.Right - 10; x += 34)
                ctx.DrawGeometry(null, trace, Poly(new Point(x, y), new Point(x + 8, y), new Point(x + 8, y + 7)));
        ctx.DrawRectangle(null, new Pen(TempBrush(m.Board), 2), new RoundedRect(mb, 6));
        Label(ctx, Text("Placa", m.Board), mb.Left + 34, mb.Bottom - 12, 13, TempBrush(m.Board));

        // RAM
        var ram = TempBrush(m.Ram);
        for (int i = 0; i < 4; i++)
            ctx.DrawRectangle(i % 2 == 1 ? Palette.B("Ceniza2") : new SolidColorBrush(Color.Parse("#0C0A09")), new Pen(i % 2 == 1 ? ram : Palette.B("Linea"), 2), new RoundedRect(new Rect(272 + i * 22, 116, 12, 118), 2));
        Label(ctx, Text("RAM", m.Ram), 316, 252, 14, ram);

        var cpuRect = new Rect(140, 130, 100, 100);
        // Fan slots from the case spec
        var L = m.Layout;
        var top = Slots(L.TopSlots, L.TopSize, horizontal: true, from: 150, to: 360, fixedAt: 40);
        var front = Slots(L.FrontSlots, L.FrontSize, horizontal: false, from: 60, to: 320, fixedAt: 462);
        var rear = Slots(L.RearSlots, L.RearSize, horizontal: false, from: 100, to: 160, fixedAt: 38);

        // Radiator under its fans, with tubes to the pump head
        if (m.IsAio)
        {
            var slots = m.RadiatorPosition switch { "front" => front, "rear" => rear, _ => top };
            if (slots.Count > 0)
            {
                var n = Math.Min(m.RadiatorSlots, slots.Count);
                var first = slots[0]; var last = slots[n - 1];
                Rect rad = m.RadiatorPosition == "top"
                    ? new Rect(first.c.X - first.r - 6, first.c.Y + first.r + 3, last.c.X - first.c.X + 2 * first.r + 12, 13)
                    : new Rect(first.c.X - first.r - 16, first.c.Y - first.r - 6, 13, last.c.Y - first.c.Y + 2 * first.r + 12);
                ctx.DrawRectangle(new SolidColorBrush(Color.Parse("#2E2826")), new Pen(Palette.B("Liquen"), 1.5), new RoundedRect(rad, 3));
                for (double x = rad.Left + 4; x < rad.Right - 3 && m.RadiatorPosition == "top"; x += 5) ctx.DrawLine(new Pen(Palette.B("Linea"), 1), new Point(x, rad.Top + 2), new Point(x, rad.Bottom - 2));
                var tube = new Pen(new SolidColorBrush(Palette.C("Liquen"), 0.7), 4, lineCap: PenLineCap.Round);
                var p0 = m.RadiatorPosition == "top" ? new Point(rad.Left + 10, rad.Bottom) : new Point(rad.Left, rad.Top + 12);
                var p1 = m.RadiatorPosition == "top" ? new Point(rad.Left + 24, rad.Bottom) : new Point(rad.Left, rad.Top + 26);
                Tube(ctx, tube, p0, cpuRect.Center + new Point(-30, -14));
                Tube(ctx, tube, p1, cpuRect.Center + new Point(-26, -24));
                // Top: under the radiator. Front/rear: above it, clear of the slots below and of the tubes.
                var name = string.IsNullOrEmpty(m.CoolerName) ? "AIO" : m.CoolerName;
                if (m.RadiatorPosition == "top") Label(ctx, name, rad.Center.X, rad.Bottom + 14, 12, Palette.B("Liquen"));
                else Label(ctx, name, rad.Left - 20, rad.Top - 12, 12, Palette.B("Liquen"));
            }
        }

        // CPU block / pump head
        var cpuB = TempBrush(m.Cpu);
        ctx.DrawRectangle(Palette.B("Ceniza"), new Pen(cpuB, 2.5), new RoundedRect(cpuRect, 8));
        var pump = m.Fans.FirstOrDefault(f => f.Role == FanRole.Pump);
        if (m.IsAio)
        {
            var c = cpuRect.Center;
            ctx.DrawEllipse(new SolidColorBrush(Color.Parse("#0C0A09")), new Pen(StatusBrush(pump), 3), c, 34, 34);
            ctx.DrawEllipse(Palette.B("Coigue"), null, c, 22, 22);
            var a = _angle.GetValueOrDefault(pump?.Position ?? "pump") * Math.PI / 180;
            ctx.DrawLine(new Pen(Palette.B("Liquen"), 3, lineCap: PenLineCap.Round), c + new Point(Math.Cos(a) * 8, Math.Sin(a) * 8), c + new Point(Math.Cos(a) * 18, Math.Sin(a) * 18));
            if (pump is not null) Label(ctx, pump.Rpm is { } pr ? $"bomba {pr:0} rpm" : "bomba", c.X, cpuRect.Bottom + 16, 12, dim);
        }
        else Fan(ctx, m.Fans.FirstOrDefault(f => f.Role == FanRole.CpuCooler), cpuRect.Center, 40);
        Label(ctx, Text("CPU", m.Cpu), cpuRect.Center.X, cpuRect.Top - 10, 16, cpuB);

        // GPU
        var gpuRect = new Rect(80, 272, 280, 58);
        var gpuB = TempBrush(m.Gpu);
        ctx.DrawRectangle(Palette.B("Ceniza"), new Pen(gpuB, 2.5), new RoundedRect(gpuRect, 6));
        var gfan = m.Fans.FirstOrDefault(f => f.Role == FanRole.Gpu);
        Fan(ctx, gfan, new Point(gpuRect.Left + 52, gpuRect.Center.Y), 23, keyOverride: "gpu-a");
        Fan(ctx, gfan, new Point(gpuRect.Right - 52, gpuRect.Center.Y), 23, keyOverride: "gpu-b");
        Label(ctx, Text("GPU", m.Gpu), gpuRect.Center.X, gpuRect.Center.Y + 1, 16, gpuB);
        if (gfan?.Rpm is { } grpm) Label(ctx, $"{grpm:0} rpm", gpuRect.Center.X, gpuRect.Bottom + 12, 12, dim);

        // PSU shroud and drive cage
        ctx.DrawRectangle(Palette.B("Ceniza"), line, new RoundedRect(new Rect(70, 370, 300, 52), 6));
        Label(ctx, "Fuente de poder", 220, 396, 13, dim);
        var cage = new Rect(392, 340, 122, 82);
        ctx.DrawRectangle(Palette.B("Ceniza"), new Pen(TempBrush(m.Storage), 2), new RoundedRect(cage, 6));
        Label(ctx, Text("Discos", m.Storage), cage.Center.X, cage.Center.Y, 14, TempBrush(m.Storage));

        DrawSlots(ctx, m, top, "top");
        DrawSlots(ctx, m, front, "front");
        DrawSlots(ctx, m, rear, "rear");

        Label(ctx, m.CaseName, 24, 26, 13, dim, anchorLeft: true);
    }

    List<(Point c, double r)> Slots(int count, int size, bool horizontal, double from, double to, double fixedAt)
    {
        var list = new List<(Point, double)>();
        if (count <= 0) return list;
        double r = size >= 140 ? 34 : 28;
        if (!horizontal) r = size >= 140 ? 42 : 36;
        double span = to - from, step = count == 1 ? 0 : Math.Min(span / (count - 1), 2 * r + (horizontal ? 14 : 20));
        double start = from + (span - step * (count - 1)) / 2;
        for (int i = 0; i < count; i++)
            list.Add(horizontal ? (new Point(start + i * step, fixedAt), r) : (new Point(fixedAt, start + i * step), r));
        if (!horizontal && fixedAt < 100) list = list.Select(x => (x.Item1, Math.Min(x.Item2, 24.0))).ToList(); // rear: narrow gap
        return list;
    }

    void DrawSlots(DrawingContext ctx, DiagramModel m, List<(Point c, double r)> slots, string area)
    {
        for (int i = 0; i < slots.Count; i++)
        {
            var (c, r) = slots[i];
            var fan = m.Fans.FirstOrDefault(f => f.Position == $"{area}-{i + 1}");
            if (fan is null)
            {
                ctx.DrawEllipse(null, new Pen(Palette.B("Linea"), 1.5, new DashStyle(new double[] { 3, 3 }, 0)), c, r, r);
                continue;
            }
            Fan(ctx, fan, c, r);
            var label = fan.Rpm is { } rpm ? $"{rpm:0} rpm" : fan.Status == FanStatus.Unassigned ? "sin canal" : "—";
            var at = area switch
            {
                "top" => new Point(c.X, c.Y + r * 0.55),       // inside the fan: the radiator sits right below
                "front" => new Point(c.X, c.Y + r + 8),
                _ => new Point(c.X, c.Y + r + 12),
            };
            Label(ctx, label, at.X, at.Y, 12, StatusBrush(fan));
        }
    }

    void Fan(DrawingContext ctx, DiagramFan? fan, Point c, double r, string? keyOverride = null)
    {
        var frame = fan is null ? Palette.B("Linea") : StatusBrush(fan);
        ctx.DrawEllipse(new SolidColorBrush(Color.Parse("#0C0A09")), new Pen(frame, 2), c, r, r);
        var a = (_angle.GetValueOrDefault(fan?.Position ?? "") + (keyOverride == "gpu-b" ? 45 : 0)) * Math.PI / 180;
        var blade = new SolidColorBrush(fan is null ? Palette.C("Linea") : Palette.C("Nalca"));
        for (int i = 0; i < 4; i++)
        {
            var t = a + i * Math.PI / 2;
            Point P(double ang, double rad) => c + new Point(Math.Cos(t + ang) * rad, Math.Sin(t + ang) * rad);
            var g = new StreamGeometry();
            using (var gc = g.Open())
            {
                gc.BeginFigure(P(0, r * 0.2), true);
                gc.QuadraticBezierTo(P(0.15, r * 0.75), P(0.62, r * 0.82));
                gc.QuadraticBezierTo(P(0.5, r * 0.45), P(0.42, r * 0.2));
                gc.EndFigure(true);
            }
            ctx.DrawGeometry(blade, null, g);
        }
        ctx.DrawEllipse(Palette.B("Coigue"), null, c, r * 0.2, r * 0.2);
    }

    static void Tube(DrawingContext ctx, Pen pen, Point a, Point b)
    {
        var g = new StreamGeometry();
        using (var gc = g.Open())
        {
            gc.BeginFigure(a, false);
            gc.CubicBezierTo(a + new Point(0, 50), b + new Point(-50, 0), b);
            gc.EndFigure(false);
        }
        ctx.DrawGeometry(null, pen, g);
    }

    static StreamGeometry Poly(params Point[] pts)
    {
        var g = new StreamGeometry();
        using var gc = g.Open();
        gc.BeginFigure(pts[0], false);
        foreach (var p in pts.Skip(1)) gc.LineTo(p);
        gc.EndFigure(false);
        return g;
    }

    static IBrush TempBrush(double? t) => new ImmutableSolidColorBrush(Palette.TempColor(t));

    static IBrush StatusBrush(DiagramFan? f) => f?.Status switch
    {
        null or FanStatus.Unassigned => Palette.B("Linea"),
        FanStatus.Fault or FanStatus.SensorLost or FanStatus.Override => Palette.B("Lava"),
        FanStatus.Identify => Palette.B("Brasa"),
        FanStatus.Auto => Palette.B("Tenue"),
        _ => Palette.B("Helecho"),
    };

    static string Text(string label, double? t) => t is null ? label : $"{label} {t:0}°";

    void Label(DrawingContext ctx, string text, double x, double y, double size, IBrush brush, bool anchorLeft = false)
    {
        var ft = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, _display, size, brush);
        var p = anchorLeft ? new Point(x, y - ft.Height / 2) : new Point(x - ft.Width / 2, y - ft.Height / 2);
        ctx.DrawRectangle(new SolidColorBrush(Color.Parse("#151110"), 0.78), null, new RoundedRect(new Rect(p.X - 4, p.Y, ft.Width + 8, ft.Height), 4));
        ctx.DrawText(ft, p);
    }
}
