using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Selva.Core;
using Selva.Core.Config;
using Selva.Core.Control;

namespace Selva.App.ViewModels;

/// <summary>One physical fan: its settings (edited in place in the config) and its live state.</summary>
public sealed partial class FanViewModel : ObservableObject
{
    readonly MainViewModel _owner;
    public FanConfig Config { get; private set; }

    public FanViewModel(MainViewModel owner, FanConfig cfg)
    {
        _owner = owner;
        Config = cfg;
    }

    public string Position => Config.Position;
    public bool IsPump => Config.Role == FanRole.Pump;
    public bool IsEditableCurve => !IsPump;

    // ---- settings ----

    public string Name
    {
        get => Config.Name;
        set { if (Config.Name == value) return; Config.Name = value; Changed(); OnPropertyChanged(); }
    }

    public RoleOption? Role
    {
        get => RoleOption.All.FirstOrDefault(r => r.Role == Config.Role);
        set
        {
            if (value is null || value.Role == Config.Role) return;
            Config.Role = value.Role;
            if (value.Role == FanRole.Pump) { Config.Mode = FanMode.Fixed; Config.FixedDuty = 100; }
            Changed(); OnPropertyChanged(nameof(IsPump)); OnPropertyChanged(nameof(IsEditableCurve)); OnPropertyChanged(nameof(RoleLabel));
        }
    }

    public string RoleLabel => RoleOption.LabelOf(Config.Role);

    public ChannelOption? Channel
    {
        get => _owner.ChannelOptions.FirstOrDefault(c => c.Id == Config.ChannelId) ?? _owner.ChannelOptions.FirstOrDefault();
        set
        {
            if (value is null || value.Id == Config.ChannelId) return;
            // A header drives one fan position; free it elsewhere.
            if (value.Id is not null)
                foreach (var other in _owner.Fans.Where(f => f != this && f.Config.ChannelId == value.Id)) { other.Config.ChannelId = null; other.OnPropertyChanged(nameof(Channel)); other.OnPropertyChanged(nameof(ChannelLabel)); }
            Config.ChannelId = value.Id;
            Changed(); OnPropertyChanged(nameof(ChannelLabel));
        }
    }

    public string ChannelLabel => Config.ChannelId is null ? "sin asignar" : _owner.ChannelName(Config.ChannelId);

    public bool IsCurve { get => Config.Mode == FanMode.Curve; set { if (value) SetMode(FanMode.Curve); } }
    public bool IsFixed { get => Config.Mode == FanMode.Fixed; set { if (value) SetMode(FanMode.Fixed); } }
    public bool IsAuto { get => Config.Mode == FanMode.Auto; set { if (value) SetMode(FanMode.Auto); } }

    void SetMode(FanMode m)
    {
        if (Config.Mode == m) return;
        Config.Mode = m;
        Changed();
        OnPropertyChanged(nameof(IsCurve)); OnPropertyChanged(nameof(IsFixed)); OnPropertyChanged(nameof(IsAuto)); OnPropertyChanged(nameof(ModeLabel));
    }

    public string ModeLabel => IsPump ? "fija (bomba)" : Config.Mode switch { FanMode.Curve => "curva", FanMode.Fixed => $"fija {Config.FixedDuty:0} %", _ => "BIOS / driver" };

    public double FixedDuty
    {
        get => Config.FixedDuty;
        set { value = Math.Round(value); if (Config.FixedDuty == value) return; Config.FixedDuty = value; Changed(); OnPropertyChanged(); OnPropertyChanged(nameof(ModeLabel)); }
    }

    public double MinDuty
    {
        get => Config.MinDuty;
        set { value = Math.Round(value); if (Config.MinDuty == value) return; Config.MinDuty = value; Changed(); OnPropertyChanged(); }
    }

    public double Hysteresis
    {
        get => Config.Hysteresis;
        set { value = Math.Round(value, 1); if (Config.Hysteresis == value) return; Config.Hysteresis = value; Changed(); OnPropertyChanged(); }
    }

    public double SmoothingSeconds
    {
        get => Config.SmoothingSeconds;
        set { value = Math.Round(value); if (Config.SmoothingSeconds == value) return; Config.SmoothingSeconds = value; Changed(); OnPropertyChanged(); }
    }

    public bool AllowZero
    {
        get => Config.AllowZero;
        set { if (Config.AllowZero == value) return; Config.AllowZero = value; Changed(); OnPropertyChanged(); }
    }

    public SourceOption? Source1
    {
        get => Opt(Config.SourceSensors.ElementAtOrDefault(0)) ?? _owner.SourceOptions.FirstOrDefault();
        set { SetSource(0, value?.Id); }
    }

    public SourceOption? Source2
    {
        get => Opt(Config.SourceSensors.ElementAtOrDefault(1)) ?? _owner.SourceOptionsWithNone[0];
        set { SetSource(1, value?.Id); }
    }

    SourceOption? Opt(string? id) => id is null ? null : _owner.SourceOptionsWithNone.FirstOrDefault(o => o.Id == id);

    void SetSource(int i, string? id)
    {
        var list = Config.SourceSensors.ToList();
        while (list.Count <= i) list.Add("");
        list[i] = id ?? "";
        list = list.Where(x => !string.IsNullOrEmpty(x)).Distinct().ToList();
        if (list.SequenceEqual(Config.SourceSensors)) return;
        if (list.Count == 0) list.Add(SensorAlias.Cpu);
        Config.SourceSensors = list;
        Changed(); OnPropertyChanged(nameof(Source1)); OnPropertyChanged(nameof(Source2));
    }

    public FanCurve Curve => Config.Curve;
    [ObservableProperty] private int _curveVersion;

    public void CurveEdited() { CurveVersion++; Changed(); }

    [RelayCommand] void PresetSilent() => SetCurve(FanCurve.Presets.Silent());
    [RelayCommand] void PresetBalanced() => SetCurve(Config.Role == FanRole.Gpu ? FanCurve.Presets.GpuBalanced() : FanCurve.Presets.Balanced());
    [RelayCommand] void PresetPerformance() => SetCurve(FanCurve.Presets.Performance());

    void SetCurve(FanCurve c) { Config.Curve = c; OnPropertyChanged(nameof(Curve)); CurveEdited(); }

    [RelayCommand]
    async Task Identify()
    {
        if (Config.ChannelId is null) { _owner.Toast("Asigna primero un canal a este ventilador."); return; }
        await _owner.IdentifyAsync(Config.ChannelId);
    }

    void Changed() => _owner.ScheduleApply();

    // ---- live state ----

    [ObservableProperty] private double _duty;
    [ObservableProperty] private string _dutyText = "—";
    [ObservableProperty] private string _rpmText = "—";
    [ObservableProperty] private string _statusText = "";
    [ObservableProperty] private IBrush _statusBrush = Brushes.Transparent;
    [ObservableProperty] private double? _sourceTemp;
    [ObservableProperty] private double? _liveDuty;

    public FanState? State { get; private set; }

    public void Update(FanState s)
    {
        State = s;
        Duty = s.Duty < 0 ? 0 : s.Duty;
        LiveDuty = s.Duty < 0 ? null : s.Duty;
        DutyText = s.Duty < 0 ? "—" : $"{s.Duty:0} %";
        RpmText = s.Rpm is { } r ? $"{r:0} rpm" : "—";
        SourceTemp = s.SourceTemp;
        (StatusText, StatusBrush) = s.Status switch
        {
            FanStatus.Ok => ("", Brushes.Transparent),
            FanStatus.Auto => ("BIOS", Palette.B("Ceniza2")),
            FanStatus.Stopped => ("0 rpm", Palette.B("Coigue")),
            FanStatus.KickStart => ("arranque", Palette.B("Coigue")),
            FanStatus.Override => ("100 %", Palette.B("Lava")),
            FanStatus.Identify => ("identificando", Palette.B("Brasa")),
            FanStatus.SensorLost => ("sin sensor", Palette.B("Lava")),
            FanStatus.Fault => ("falla", Palette.B("Lava")),
            FanStatus.Unassigned => ("sin canal", Palette.B("Ceniza2")),
            _ => ("", Brushes.Transparent)
        };
    }

    public void RefreshAll() => OnPropertyChanged(string.Empty);
}
