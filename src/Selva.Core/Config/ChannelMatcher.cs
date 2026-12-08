namespace Selva.Core.Config;

/// <summary>
/// Guess of which header drives which fan, from the names the board reports and, when known,
/// from which headers are spinning. A header that reads 0 rpm usually has nothing plugged in, so
/// spinning headers are preferred; the user confirms each one with "Identificar".
/// </summary>
public static class ChannelMatcher
{
    public static int AutoAssign(SelvaConfig cfg, IReadOnlyList<FanChannelInfo> channels, IReadOnlyDictionary<string, double?>? rpm = null)
    {
        var used = new HashSet<string>(cfg.Fans.Where(f => f.ChannelId is not null && channels.Any(c => c.Id == f.ChannelId)).Select(f => f.ChannelId!));
        bool knowRpm = rpm is not null && rpm.Values.Any(v => v is not null);
        bool Spin(FanChannelInfo c) => rpm is not null && rpm.TryGetValue(c.Id, out var r) && r is > 0;
        int assigned = 0;

        bool Take(FanConfig fan, Func<FanChannelInfo, bool> match)
        {
            if (fan.ChannelId is not null && channels.Any(c => c.Id == fan.ChannelId)) return false;
            var ch = channels.Where(c => !used.Contains(c.Id) && match(c)).OrderByDescending(Spin).FirstOrDefault();
            if (ch is null) return false;
            fan.ChannelId = ch.Id; used.Add(ch.Id); assigned++;
            return true;
        }

        static bool Has(FanChannelInfo c, params string[] words) => words.Any(w => c.Name.Contains(w, StringComparison.OrdinalIgnoreCase));
        static bool Board(FanChannelInfo c) => c.HardwareKind != HardwareKind.Gpu;
        static bool IsPumpHeader(FanChannelInfo c) => Has(c, "pump", "aio", "w_pump", "bomba");
        static bool IsCpuHeader(FanChannelInfo c) => Has(c, "CPU Fan", "CPU_FAN") && !Has(c, "opt");
        static bool IsCpuOpt(FanChannelInfo c) => Has(c, "CPU Optional", "CPU_OPT", "CPU Opt");
        static bool IsCase(FanChannelInfo c) => Has(c, "Chassis", "System", "SYS_FAN", "Case");

        IEnumerable<FanConfig> Role(params FanRole[] roles) => cfg.Fans.Where(f => roles.Contains(f.Role));

        // Order matters: the pump claims its header before the radiator fan, both before case fans.
        foreach (var fan in Role(FanRole.Gpu))
            Take(fan, c => c.HardwareKind == HardwareKind.Gpu);

        foreach (var fan in Role(FanRole.Pump))
        {
            if (knowRpm && (Take(fan, c => IsPumpHeader(c) && Spin(c)) || Take(fan, c => IsCpuHeader(c) && Spin(c)))) continue;
            if (!Take(fan, IsPumpHeader)) Take(fan, IsCpuHeader);
        }

        foreach (var fan in Role(FanRole.RadiatorFan, FanRole.CpuCooler))
        {
            if (knowRpm && (Take(fan, c => IsCpuOpt(c) && Spin(c)) || Take(fan, c => IsCpuHeader(c) && Spin(c)))) continue;
            Take(fan, IsCpuOpt);
        }

        // Case fans: chassis/system headers in board order; front first, then rear, then top.
        foreach (var fan in Role(FanRole.Front, FanRole.Rear, FanRole.Top).OrderBy(f => f.Role switch { FanRole.Front => 0, FanRole.Rear => 1, _ => 2 }))
        {
            if (knowRpm && Take(fan, c => Board(c) && IsCase(c) && Spin(c))) continue;
            Take(fan, c => Board(c) && IsCase(c));
        }

        // Whatever is still free and spinning goes to a fan still without a header ("Fan Control #3" names).
        if (knowRpm)
            foreach (var fan in cfg.Fans.Where(f => f.Role != FanRole.Gpu))
                Take(fan, c => Board(c) && Spin(c));
        return assigned;
    }

    /// <summary>
    /// Frees every board fan whose header reads 0 rpm and assigns again, preferring headers that spin.
    /// Returns the fans whose header changed.
    /// </summary>
    public static List<(FanConfig Fan, string? From, string? To)> Reassign(SelvaConfig cfg, IReadOnlyList<FanChannelInfo> channels, IReadOnlyDictionary<string, double?> rpm)
    {
        var before = cfg.Fans.ToDictionary(f => f, f => f.ChannelId);
        foreach (var f in cfg.Fans)
            if (f.Role != FanRole.Gpu && f.ChannelId is { } id && !(rpm.TryGetValue(id, out var r) && r is > 0))
                f.ChannelId = null;
        AutoAssign(cfg, channels, rpm);
        // A fan that found nothing better keeps its old header.
        foreach (var f in cfg.Fans)
            if (f.ChannelId is null && before[f] is { } old && !cfg.Fans.Any(o => o.ChannelId == old)) f.ChannelId = old;
        return cfg.Fans.Where(f => before[f] != f.ChannelId).Select(f => (f, before[f], f.ChannelId)).ToList();
    }
}
