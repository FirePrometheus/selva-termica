using Selva.Core.Control;
using Selva.Core.Specs;

namespace Selva.Core.Config;

/// <summary>
/// The starting configuration, as the PC is actually built: a Thermaltake H200 TG RGB with the
/// Corsair H55 (120 mm radiator) in the upper front slot as intake, one more front intake below
/// it, two exhaust fans in the roof and no rear fan. Channels are bound on first run by
/// <see cref="ChannelMatcher"/> or by the user with "Identificar".
/// </summary>
public static class DefaultBuild
{
    public static SelvaConfig Create()
    {
        var cfg = new SelvaConfig
        {
            Fans =
            {
                new FanConfig { Position = "front-1", Name = "Radiador H55", Role = FanRole.RadiatorFan,
                    SourceSensors = { SensorAlias.Cpu }, Curve = FanCurve.Presets.Balanced(), MinDuty = 25 },
                new FanConfig { Position = "front-3", Name = "Frontal inferior", Role = FanRole.Front,
                    SourceSensors = { SensorAlias.Cpu, SensorAlias.Gpu }, Curve = FanCurve.Presets.Case(), MinDuty = 25 },
                new FanConfig { Position = "top-1", Name = "Techo delantero", Role = FanRole.Top,
                    SourceSensors = { SensorAlias.Cpu, SensorAlias.Gpu }, Curve = FanCurve.Presets.Case(), MinDuty = 25 },
                new FanConfig { Position = "top-2", Name = "Techo trasero", Role = FanRole.Top,
                    SourceSensors = { SensorAlias.Cpu, SensorAlias.Gpu }, Curve = FanCurve.Presets.Case(), MinDuty = 25 },
                new FanConfig { Position = "pump", Name = "Bomba H55", Role = FanRole.Pump,
                    Mode = FanMode.Fixed, FixedDuty = 100, MinDuty = 100, SourceSensors = { SensorAlias.Cpu } },
                new FanConfig { Position = "gpu", Name = "Ventiladores GPU", Role = FanRole.Gpu, Mode = FanMode.Auto,
                    SourceSensors = { SensorAlias.Gpu }, Curve = FanCurve.Presets.GpuBalanced(), MinDuty = 30, RampDown = 3 },
            },
            Components = { SpecCatalog.Builtin.Find("Thermaltake H200 TG RGB")!, SpecCatalog.Builtin.Find("Corsair Hydro Series H55")! },
            ActiveProfile = "Equilibrado",
        };
        cfg.Profiles.AddRange(Profiles(cfg.Fans));
        return cfg;
    }

    /// <summary>Silencio, Equilibrado and Rendimiento for every fan except the pump and the GPU.</summary>
    public static List<Profile> Profiles(IEnumerable<FanConfig> fans)
    {
        var list = fans.ToList();
        return new List<Profile> { Make("Silencio", FanCurve.Presets.Silent()), Make("Equilibrado", null), Make("Rendimiento", FanCurve.Presets.Performance()) };

        Profile Make(string name, FanCurve? curve)
        {
            var p = new Profile { Name = name };
            foreach (var f in list.Where(f => f.Role is not (FanRole.Pump or FanRole.Gpu)))
                p.Curves[f.Position] = (curve ?? f.Curve).Clone();
            return p;
        }
    }

    public static void ApplyProfile(SelvaConfig cfg, string name)
    {
        var p = cfg.Profiles.FirstOrDefault(x => x.Name == name);
        if (p is null) return;
        foreach (var (pos, curve) in p.Curves)
            if (cfg.Fan(pos) is { } f) f.Curve = curve.Clone();
        cfg.ActiveProfile = name;
    }
}
