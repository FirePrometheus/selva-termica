using Avalonia.Media.Immutable;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using Selva.Core;

namespace Selva.App.ViewModels;

public sealed partial class SensorTileViewModel : ObservableObject
{
    const int HistoryLength = 90;
    readonly double[] _hist = new double[HistoryLength];
    int _count;

    public SensorInfo Info { get; }
    public string Title { get; }
    public string Group { get; }

    [ObservableProperty] private string _valueText = "—";
    [ObservableProperty] private string _maxText = "";
    [ObservableProperty] private IBrush _accent = Brushes.Gray;
    [ObservableProperty] private IReadOnlyList<double> _history = Array.Empty<double>();
    public double? Value { get; private set; }

    public SensorTileViewModel(SensorInfo info)
    {
        Info = info;
        Group = GroupOf(info);
        Title = Group + " · " + Short(info.Name);
    }

    public static string GroupOf(SensorInfo s) => s.HardwareKind switch
    {
        HardwareKind.Cpu => "CPU",
        HardwareKind.Gpu => "GPU",
        HardwareKind.Memory => "RAM",
        HardwareKind.Storage => "Disco " + Short(s.Hardware),
        HardwareKind.SuperIo or HardwareKind.Motherboard => "Placa",
        HardwareKind.Cooler => "AIO",
        _ => s.Hardware
    };

    static string Short(string s) => s.Length > 22 ? s[..21] + "…" : s;

    public void Update(SensorValue v)
    {
        Value = v.Value;
        ValueText = v.Value is { } x ? $"{x:0.0} {Info.Unit}" : "—";
        MaxText = v.Max is { } m ? $"máx. {m:0.0}" : "";
        Accent = new ImmutableSolidColorBrush(Info.Kind == SensorKind.Temperature ? Palette.TempColor(v.Value) : Palette.C("Nalca"));
        if (v.Value is { } val)
        {
            Array.Copy(_hist, 1, _hist, 0, HistoryLength - 1);
            _hist[^1] = val;
            _count = Math.Min(_count + 1, HistoryLength);
            History = _hist[(HistoryLength - _count)..];
        }
    }
}
