using Selva.Core.Control;
using Selva.Core.Specs;

namespace Selva.Core.Config;

public enum SourceMode { Max, Average }

/// <summary>
/// One physical fan (or pump) in the case. <see cref="Position"/> is where it sits;
/// <see cref="ChannelId"/> is the header or controller output that drives it.
/// </summary>
public sealed class FanConfig
{
    public string Position { get; set; } = "";
    public string Name { get; set; } = "";
    public FanRole Role { get; set; }
    public string? ChannelId { get; set; }
    public FanMode Mode { get; set; } = FanMode.Curve;
    public double FixedDuty { get; set; } = 50;
    public List<string> SourceSensors { get; set; } = new();
    public SourceMode SourceMode { get; set; } = SourceMode.Max;
    public FanCurve Curve { get; set; } = FanCurve.Presets.Balanced();
    public double MinDuty { get; set; } = 20;
    public bool AllowZero { get; set; }
    public double Hysteresis { get; set; } = 3;
    /// <summary>
    /// Time constant (s) of the moving average applied to the source temperature. Ryzen reports
    /// 10 °C jumps within a second at light load; without smoothing the fans chase every spike.
    /// </summary>
    public double SmoothingSeconds { get; set; } = 6;
    /// <summary>Largest duty increase per second, in % points.</summary>
    public double RampUp { get; set; } = 12;
    /// <summary>Largest duty decrease per second, in % points. Slower than up so noise does not pump.</summary>
    public double RampDown { get; set; } = 4;
    /// <summary>Fan size in mm, used by the virtual PC.</summary>
    public int SizeMm { get; set; } = 120;

    public FanConfig Clone()
    {
        var c = (FanConfig)MemberwiseClone();
        c.SourceSensors = new List<string>(SourceSensors);
        c.Curve = Curve.Clone();
        return c;
    }
}

public sealed class SafetyConfig
{
    public double CriticalCpu { get; set; } = 95;
    public double CriticalGpu { get; set; } = 90;
    /// <summary>The critical temperature must hold this long before every fan goes to 100 % (ignores one-second spikes).</summary>
    public double CriticalSeconds { get; set; } = 3;
    /// <summary>Seconds without a successful control cycle before every channel is handed back to the BIOS.</summary>
    public int WatchdogSeconds { get; set; } = 5;
    /// <summary>A fan driven at or above this duty that reports 0 rpm for <see cref="FaultSeconds"/> is reported as failed.</summary>
    public double FaultMinDuty { get; set; } = 40;
    public int FaultSeconds { get; set; } = 6;
    public double PumpMinDuty { get; set; } = 100;
    public int KickStartDuty { get; set; } = 60;
    public double KickStartSeconds { get; set; } = 2;
}

public sealed class SamplingConfig
{
    public int FastMs { get; set; } = 1000;
    public int MediumMs { get; set; } = 5000;
    public int SlowMs { get; set; } = 30000;
}

public sealed class Profile
{
    public string Name { get; set; } = "";
    /// <summary>Curve per fan position.</summary>
    public Dictionary<string, FanCurve> Curves { get; set; } = new();
}

public sealed class SelvaConfig
{
    /// <summary>2: the real layout of this PC (radiator in front, two roof fans, no rear fan). See <see cref="ConfigMigration"/>.</summary>
    public int Version { get; set; } = ConfigMigration.Current;
    public string Theme { get; set; } = "selva";
    public bool Animations { get; set; } = true;
    public List<FanConfig> Fans { get; set; } = new();
    public SafetyConfig Safety { get; set; } = new();
    public SamplingConfig Sampling { get; set; } = new();
    public List<Profile> Profiles { get; set; } = new();
    public string? ActiveProfile { get; set; }
    public List<ComponentSpec> Components { get; set; } = new();
    /// <summary>Set once the components the PC reports about itself were added on first run.</summary>
    public bool InventoryMerged { get; set; }
    /// <summary>Set by a migration that moved fans: on the next start, fans on silent headers move to spinning ones.</summary>
    public bool ReassignPending { get; set; }
    /// <summary>Headers before the last automatic reassignment (position → channel), so it can be undone.</summary>
    public Dictionary<string, string?>? PreviousChannels { get; set; }

    public FanConfig? Fan(string position) => Fans.FirstOrDefault(f => f.Position == position);

    public SelvaConfig Clone() => Json.Clone(this);

    /// <summary>Clamps every user-editable number to a safe range. Run on anything that arrives over IPC.</summary>
    public SelvaConfig Sanitize()
    {
        Safety.CriticalCpu = Math.Clamp(Safety.CriticalCpu, 60, 105);
        Safety.CriticalGpu = Math.Clamp(Safety.CriticalGpu, 60, 100);
        Safety.CriticalSeconds = Math.Clamp(Safety.CriticalSeconds, 0, 15);
        Safety.WatchdogSeconds = Math.Clamp(Safety.WatchdogSeconds, 2, 30);
        Safety.PumpMinDuty = Math.Clamp(Safety.PumpMinDuty, 60, 100);
        Safety.FaultSeconds = Math.Clamp(Safety.FaultSeconds, 3, 60);
        Sampling.FastMs = Math.Clamp(Sampling.FastMs, 250, 5000);
        Sampling.MediumMs = Math.Clamp(Sampling.MediumMs, Sampling.FastMs, 60000);
        Sampling.SlowMs = Math.Clamp(Sampling.SlowMs, Sampling.MediumMs, 600000);
        foreach (var f in Fans)
        {
            f.Curve = (f.Curve ?? FanCurve.Presets.Balanced()).Normalize();
            f.MinDuty = Math.Clamp(f.MinDuty, 0, 100);
            f.FixedDuty = Math.Clamp(f.FixedDuty, 0, 100);
            f.Hysteresis = Math.Clamp(f.Hysteresis, 0, 10);
            f.SmoothingSeconds = Math.Clamp(f.SmoothingSeconds, 0, 30);
            f.RampUp = Math.Clamp(f.RampUp, 1, 100);
            f.RampDown = Math.Clamp(f.RampDown, 1, 100);
            f.SourceSensors ??= new();
            if (f.Role == FanRole.Pump) { f.AllowZero = false; f.MinDuty = Math.Max(f.MinDuty, Safety.PumpMinDuty); }
        }
        return this;
    }
}
