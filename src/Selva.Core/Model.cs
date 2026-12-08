namespace Selva.Core;

public enum SensorKind { Temperature, Fan, Control, Load, Power, Clock, Other }

public enum HardwareKind { Cpu, Gpu, Motherboard, SuperIo, Memory, Storage, Cooler, Other }

/// <summary>How often a piece of hardware is read. Reading less is the main way to stay cheap.</summary>
public enum UpdateClass { Fast, Medium, Slow }

public sealed record SensorInfo(string Id, string Name, string Hardware, HardwareKind HardwareKind, SensorKind Kind)
{
    public string Unit => Kind switch
    {
        SensorKind.Temperature => "°C",
        SensorKind.Fan => "rpm",
        SensorKind.Control or SensorKind.Load => "%",
        SensorKind.Power => "W",
        SensorKind.Clock => "MHz",
        _ => ""
    };
}

/// <summary>A controllable fan output: a motherboard header, a GPU cooler, an AIO channel.</summary>
public sealed record FanChannelInfo(string Id, string Name, string Hardware, HardwareKind HardwareKind, string? RpmSensorId);

public sealed class SensorValue
{
    public string Id { get; set; } = "";
    public float? Value { get; set; }
    public float? Min { get; set; }
    public float? Max { get; set; }
}

public enum FanMode { Curve, Fixed, Auto }

public enum FanRole { Unassigned, Front, Rear, Top, RadiatorFan, Pump, Gpu, CpuCooler, Other }

public enum FanStatus { Ok, Auto, Stopped, KickStart, Override, Identify, SensorLost, Fault, Unassigned }

public sealed class FanState
{
    public string Position { get; set; } = "";
    public string Name { get; set; } = "";
    public string? ChannelId { get; set; }
    public FanRole Role { get; set; }
    public double Duty { get; set; }
    public double? Rpm { get; set; }
    public double? SourceTemp { get; set; }
    public FanStatus Status { get; set; }
}

public sealed class Snapshot
{
    public long Seq { get; set; }
    public DateTimeOffset Time { get; set; }
    public List<SensorValue> Sensors { get; set; } = new();
    public List<FanState> Fans { get; set; } = new();
    public List<string> Alerts { get; set; } = new();
    public bool SafeMode { get; set; }
    public bool Simulated { get; set; }
    public string Backend { get; set; } = "";
    /// <summary>Speed of every fan header (channel id → rpm), assigned or not; null when it has no reading.</summary>
    public Dictionary<string, double?> ChannelRpm { get; set; } = new();
    /// <summary>CPU used by the sampling process itself, as % of one core.</summary>
    public double SelfCpuPercent { get; set; }
    public double SelfMemoryMb { get; set; }
}

/// <summary>What the engine knows about the machine; sent once per connection.</summary>
public sealed class MachineInfo
{
    public string Backend { get; set; } = "";
    public bool Simulated { get; set; }
    public List<SensorInfo> Sensors { get; set; } = new();
    public List<FanChannelInfo> Channels { get; set; } = new();
    public List<string> Notes { get; set; } = new();
    /// <summary>Components the PC reports about itself (WMI/SMBIOS and sensor names). Cases, coolers and fans never appear here.</summary>
    public List<DetectedPart> Detected { get; set; } = new();
}

/// <summary>One component read from the PC itself, with the spec fields that could be read.</summary>
public sealed class DetectedPart
{
    public string Kind { get; set; } = "";
    public string Model { get; set; } = "";
    public Dictionary<string, string> Fields { get; set; } = new();
}
