using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Selva.App.Controls;

/// <summary>Last minute and a half of a sensor, scaled to its own range.</summary>
public sealed class Sparkline : Control
{
    public static readonly StyledProperty<IReadOnlyList<double>?> ValuesProperty = AvaloniaProperty.Register<Sparkline, IReadOnlyList<double>?>(nameof(Values));
    public static readonly StyledProperty<IBrush?> StrokeProperty = AvaloniaProperty.Register<Sparkline, IBrush?>(nameof(Stroke));
    public IReadOnlyList<double>? Values { get => GetValue(ValuesProperty); set => SetValue(ValuesProperty, value); }
    public IBrush? Stroke { get => GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }

    static Sparkline() => AffectsRender<Sparkline>(ValuesProperty, StrokeProperty);

    public override void Render(DrawingContext ctx)
    {
        var v = Values;
        if (v is null || v.Count < 2 || Bounds.Width < 4) return;
        double min = v.Min(), max = v.Max();
        if (max - min < 4) { var mid = (max + min) / 2; min = mid - 2; max = mid + 2; }
        double w = Bounds.Width, h = Bounds.Height, n = 90;
        var g = new StreamGeometry();
        using (var gc = g.Open())
        {
            for (int i = 0; i < v.Count; i++)
            {
                var p = new Point(w - (v.Count - 1 - i) * (w / (n - 1)), h - 1 - (v[i] - min) / (max - min) * (h - 2));
                if (i == 0) gc.BeginFigure(p, false); else gc.LineTo(p);
            }
            gc.EndFigure(false);
        }
        ctx.DrawGeometry(null, new Pen(Stroke ?? Brushes.Gray, 1.5), g);
    }
}
