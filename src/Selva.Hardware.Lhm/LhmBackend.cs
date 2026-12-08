using System.Reflection;
using LibreHardwareMonitor.Hardware;
using Selva.Core;
using Selva.Core.Hardware;

namespace Selva.Hardware.Lhm;

/// <summary>
/// Real hardware through LibreHardwareMonitorLib (MPL-2.0). Low-level access goes through the
/// PawnIO driver, which must be installed separately; without it CPU temperatures and motherboard
/// fan headers are not available, while GPU and disk sensors still work.
/// </summary>
public sealed class LhmBackend : IHardwareBackend
{
    readonly Computer _pc = new()
    {
        IsCpuEnabled = true, IsGpuEnabled = true, IsMotherboardEnabled = true, IsControllerEnabled = true,
        IsMemoryEnabled = true, IsStorageEnabled = true,
        IsNetworkEnabled = false, IsBatteryEnabled = false, IsPsuEnabled = false,
    };
    readonly Dictionary<string, ISensor> _sensors = new();
    readonly Dictionary<string, ISensor> _controls = new();
    readonly HashSet<string> _software = new();
    readonly Dictionary<UpdateClass, List<IHardware>> _byClass = new();
    readonly object _lock = new();
    bool _open;

    public string Name => "LibreHardwareMonitor";
    public bool IsSimulated => false;

    public MachineInfo Open()
    {
        var info = new MachineInfo { Backend = Name };
        lock (_lock)
        {
            _pc.Open();
            _open = true;
            foreach (var c in Enum.GetValues<UpdateClass>()) _byClass[c] = new();
            foreach (var hw in _pc.Hardware)
            {
                _byClass[ClassOf(hw.HardwareType)].Add(hw);
                hw.Update();
                foreach (var sub in hw.SubHardware) sub.Update();
            }
            foreach (var hw in All(_pc.Hardware))
            {
                var kind = Kind(hw.HardwareType);
                foreach (var s in hw.Sensors)
                {
                    var sk = Kind(s.SensorType);
                    if (sk is null) continue;
                    if (sk == SensorKind.Load && !(s.Name.Contains("Total") || s.Name.Contains("GPU Core"))) continue;
                    if (sk == SensorKind.Power && !(s.Name.Contains("Package") || s.Name.Contains("GPU"))) continue;
                    var id = s.Identifier.ToString();
                    _sensors[id] = s;
                    info.Sensors.Add(new SensorInfo(id, s.Name, hw.Name, kind, sk.Value));
                    if (s.SensorType == SensorType.Control && s.Control is not null)
                    {
                        _controls[id] = s;
                        var rpm = hw.Sensors.FirstOrDefault(f => f.SensorType == SensorType.Fan && f.Index == s.Index)
                               ?? hw.Sensors.FirstOrDefault(f => f.SensorType == SensorType.Fan && f.Name == s.Name);
                        info.Channels.Add(new FanChannelInfo(id, s.Name, hw.Name, kind, rpm?.Identifier.ToString()));
                    }
                }
            }
        }
        if (PawnIoInstalled() is false)
            info.Notes.Add("PawnIO no está instalado: sin él no hay temperatura de CPU ni control de los cabezales de la placa. Instálalo desde https://pawnio.eu y reinicia el servicio.");
        if (!info.Channels.Any(c => c.HardwareKind is HardwareKind.SuperIo or HardwareKind.Motherboard))
            info.Notes.Add("No se encontraron cabezales de ventilador controlables en la placa base. Puede faltar PawnIO o el chip Super I/O de tu placa no está soportado.");
        return info;
    }

    static IEnumerable<IHardware> All(IEnumerable<IHardware> hws)
    {
        foreach (var h in hws)
        {
            yield return h;
            foreach (var s in All(h.SubHardware)) yield return s;
        }
    }

    static UpdateClass ClassOf(HardwareType t) => t switch
    {
        HardwareType.Memory => UpdateClass.Medium,
        HardwareType.Storage => UpdateClass.Slow,
        _ => UpdateClass.Fast
    };

    static HardwareKind Kind(HardwareType t) => t switch
    {
        HardwareType.Cpu => HardwareKind.Cpu,
        HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel => HardwareKind.Gpu,
        HardwareType.Motherboard => HardwareKind.Motherboard,
        HardwareType.SuperIO or HardwareType.EmbeddedController => HardwareKind.SuperIo,
        HardwareType.Memory => HardwareKind.Memory,
        HardwareType.Storage => HardwareKind.Storage,
        HardwareType.Cooler => HardwareKind.Cooler,
        _ => HardwareKind.Other
    };

    static SensorKind? Kind(SensorType t) => t switch
    {
        SensorType.Temperature => SensorKind.Temperature,
        SensorType.Fan => SensorKind.Fan,
        SensorType.Control => SensorKind.Control,
        SensorType.Load => SensorKind.Load,
        SensorType.Power => SensorKind.Power,
        _ => null
    };

    static bool? PawnIoInstalled()
    {
        try
        {
            var t = typeof(Computer).Assembly.GetType("LibreHardwareMonitor.PawnIo.PawnIo");
            var p = t?.GetProperty("IsInstalled", BindingFlags.Public | BindingFlags.Static);
            return p?.GetValue(null) as bool?;
        }
        catch { return null; }
    }

    public void Update(IReadOnlyCollection<UpdateClass> due)
    {
        lock (_lock)
        {
            if (!_open) return;
            foreach (var c in due)
                foreach (var hw in _byClass[c])
                {
                    try
                    {
                        hw.Update();
                        foreach (var sub in hw.SubHardware) sub.Update();
                    }
                    catch (Exception) { /* one failing device must not stop the others */ }
                }
        }
    }

    public float? Read(string sensorId) => _sensors.TryGetValue(sensorId, out var s) ? s.Value : null;

    public bool SetDuty(string channelId, double duty)
    {
        lock (_lock)
        {
            if (!_controls.TryGetValue(channelId, out var s) || s.Control is null) return false;
            var c = s.Control;
            var v = (float)Math.Clamp(duty, Math.Max(0, c.MinSoftwareValue), Math.Min(100, c.MaxSoftwareValue));
            c.SetSoftware(v);
            _software.Add(channelId);
            return true;
        }
    }

    public void Restore(string channelId)
    {
        lock (_lock)
        {
            if (_controls.TryGetValue(channelId, out var s) && s.Control is not null) { s.Control.SetDefault(); _software.Remove(channelId); }
        }
    }

    public void RestoreAll()
    {
        lock (_lock)
            foreach (var id in _software.ToList())
                try { _controls[id].Control?.SetDefault(); _software.Remove(id); } catch { }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (!_open) return;
            foreach (var id in _software.ToList()) try { _controls[id].Control?.SetDefault(); } catch { }
            _software.Clear();
            _pc.Close();
            _open = false;
        }
    }
}
