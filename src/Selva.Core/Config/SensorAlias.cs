namespace Selva.Core.Config;

/// <summary>
/// Portable names for the sensors a curve usually follows. Concrete sensor ids differ per board
/// and per backend, so defaults use these and they are resolved against the real sensor list.
/// </summary>
public static class SensorAlias
{
    public const string Cpu = "@cpu";
    public const string Gpu = "@gpu";
    public const string Board = "@board";

    public static readonly string[] All = { Cpu, Gpu, Board };

    public static string Label(string alias) => alias switch
    {
        Cpu => "CPU (principal)",
        Gpu => "GPU (núcleo)",
        Board => "Placa base",
        _ => alias
    };

    public static string? Resolve(string idOrAlias, IReadOnlyList<SensorInfo> sensors)
    {
        if (!idOrAlias.StartsWith('@')) return sensors.Any(s => s.Id == idOrAlias) ? idOrAlias : null;
        var temps = sensors.Where(s => s.Kind == SensorKind.Temperature).ToList();
        return idOrAlias switch
        {
            Cpu => Pick(temps.Where(s => s.HardwareKind == HardwareKind.Cpu),
                       "Tctl/Tdie", "Tctl", "Tdie", "CPU Package", "Package", "Core Max", "Core Average", "CPU"),
            Gpu => Pick(temps.Where(s => s.HardwareKind == HardwareKind.Gpu), "GPU Core", "Core", "GPU Hot Spot"),
            Board => Pick(temps.Where(s => s.HardwareKind is HardwareKind.SuperIo or HardwareKind.Motherboard),
                       "System", "Motherboard", "Temperature #1"),
            _ => null
        };
    }

    static string? Pick(IEnumerable<SensorInfo> candidates, params string[] preferred)
    {
        var list = candidates.ToList();
        foreach (var name in preferred)
        {
            var hit = list.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                   ?? list.FirstOrDefault(s => s.Name.Contains(name, StringComparison.OrdinalIgnoreCase));
            if (hit is not null) return hit.Id;
        }
        return list.FirstOrDefault()?.Id;
    }
}
