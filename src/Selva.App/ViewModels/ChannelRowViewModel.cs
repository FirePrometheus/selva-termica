using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using Selva.Core;

namespace Selva.App.ViewModels;

/// <summary>One fan header as the board reports it, with its live speed and the fan assigned to it.</summary>
public sealed partial class ChannelRowViewModel(FanChannelInfo info) : ObservableObject
{
    public FanChannelInfo Info { get; } = info;
    public string Id => Info.Id;
    public bool BuiltIn => Selva.Core.Config.ChannelMatcher.IsBuiltIn(Info);
    public string Name => Info.HardwareKind == HardwareKind.Gpu ? $"{Info.Name} (GPU)" : Info.Name;

    [ObservableProperty] private string _rpmText = "—";
    [ObservableProperty] private IBrush _rpmBrush = Brushes.Gray;
    [ObservableProperty] private string _assignedText = "";
    [ObservableProperty] private IBrush _assignedBrush = Brushes.Gray;
    public double? Rpm { get; private set; }

    public void Update(double? rpm, string? fanName)
    {
        Rpm = rpm;
        bool spinning = rpm is > 0;
        RpmText = rpm is { } r ? $"{r:0} rpm" : "—";
        RpmBrush = spinning ? Palette.B("Helecho") : Palette.B("Tenue");
        if (BuiltIn && fanName is null) { (AssignedText, AssignedBrush) = ("ventilador propio de la placa · lo controla la BIOS", Palette.B("Tenue")); return; }
        (AssignedText, AssignedBrush) = (fanName, spinning) switch
        {
            (not null, true) => ($"→ {fanName}", Palette.B("Liquen")),
            (not null, false) => ($"→ {fanName} · sin giro", Palette.B("Brasa")),
            (null, true) when rpm > Selva.Core.Config.ChannelMatcher.PumpLikeRpm => ("libre · gira como una bomba", Palette.B("Brasa")),
            (null, true) => ("libre · girando", Palette.B("Brasa")),
            _ => ("libre", Palette.B("Tenue")),
        };
    }
}
