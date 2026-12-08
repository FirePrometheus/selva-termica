using System.Text.RegularExpressions;
using Selva.Core;
using Selva.Core.Config;
using Selva.Core.Specs;

namespace Selva.App.Controls;

public sealed record DiagramFan(string Position, string Name, FanRole Role, double? Rpm, double Duty, FanStatus Status, int SizeMm);

/// <summary>Everything the virtual PC drawing needs, rebuilt from the config, the machine and the latest snapshot.</summary>
public sealed record DiagramModel(
    CaseLayout Layout,
    IReadOnlyList<DiagramFan> Fans,
    double? Cpu, double? Gpu, double? Board, double? Ram, double? Storage,
    string CaseName, string CoolerName, string GpuName, string CpuName,
    bool IsAio, int RadiatorSlots, string RadiatorPosition,
    bool Animate)
{
    public static DiagramModel From(SelvaConfig cfg, MachineInfo m, Snapshot s)
    {
        var values = s.Sensors.ToDictionary(v => v.Id, v => v.Value);
        double? Temp(string? id) => id is not null && values.TryGetValue(id, out var v) && v is { } f ? f : null;
        double? MaxOf(HardwareKind k) => m.Sensors.Where(x => x.Kind == SensorKind.Temperature && x.HardwareKind == k)
            .Select(x => Temp(x.Id)).Where(x => x is > 0 and < 150).DefaultIfEmpty(null).Max();

        var caseSpec = cfg.Components.FirstOrDefault(c => c.Kind == "case");
        var cooler = cfg.Components.FirstOrDefault(c => c.Kind == "cooler");
        var gpu = cfg.Components.FirstOrDefault(c => c.Kind == "gpu");
        var cpu = cfg.Components.FirstOrDefault(c => c.Kind == "cpu");
        bool aio = cooler?.Get("tipo")?.Contains("AIO", StringComparison.OrdinalIgnoreCase) == true
                   || cfg.Fans.Any(f => f.Role is FanRole.Pump or FanRole.RadiatorFan);
        int radSlots = 1;
        if (cooler?.Get("radiador_dimensiones") is { } rd && Regex.Match(rd, @"(\d{3})") is { Success: true } mm)
            radSlots = Math.Clamp((int)Math.Round(int.Parse(mm.Groups[1].Value) / 120.0), 1, 3);
        var radFan = cfg.Fans.FirstOrDefault(f => f.Role == FanRole.RadiatorFan);
        var radPos = radFan?.Position.Split('-')[0] ?? "top";

        var fans = cfg.Fans.Select(f =>
        {
            var st = s.Fans.FirstOrDefault(x => x.Position == f.Position);
            return new DiagramFan(f.Position, f.Name, f.Role, st?.Rpm, st?.Duty ?? 0, st?.Status ?? FanStatus.Unassigned, f.SizeMm);
        }).ToList();

        string gpuName = gpu?.Model ?? m.Sensors.FirstOrDefault(x => x.HardwareKind == HardwareKind.Gpu)?.Hardware ?? "GPU";
        string cpuName = cpu?.Model ?? m.Sensors.FirstOrDefault(x => x.HardwareKind == HardwareKind.Cpu)?.Hardware ?? "CPU";
        var cpuMain = SensorAlias.Resolve(SensorAlias.Cpu, m.Sensors);
        var gpuMain = SensorAlias.Resolve(SensorAlias.Gpu, m.Sensors);
        var board = SensorAlias.Resolve(SensorAlias.Board, m.Sensors);

        return new DiagramModel(
            CaseLayout.FromSpec(caseSpec), fans,
            Temp(cpuMain) ?? MaxOf(HardwareKind.Cpu), Temp(gpuMain) ?? MaxOf(HardwareKind.Gpu), Temp(board),
            MaxOf(HardwareKind.Memory), MaxOf(HardwareKind.Storage),
            caseSpec?.Model ?? "Caja", cooler?.Model ?? "", gpuName, cpuName,
            aio, radSlots, radPos, cfg.Animations);
    }
}
