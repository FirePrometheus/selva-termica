namespace Selva.Core.Config;

/// <summary>
/// Guess of which header drives which fan, from the names the board reports and, when known,
/// from which headers are spinning. A header that reads 0 rpm usually has nothing plugged in, so
/// spinning headers are preferred; the user confirms each one with "Identificar".
/// </summary>
public static class ChannelMatcher
{
    /// <summary>Above this a header is more likely a pump than a 120/140 mm case fan.</summary>
    public const double PumpLikeRpm = 3000;

    /// <summary>
    /// Headers wired to a fan that is part of the board itself (X570 chipset fan, VRM fan). Their
    /// small fans spin at 4000+ rpm and must stay under BIOS control: never assign them to a case fan.
    /// </summary>
    public static bool IsBuiltIn(FanChannelInfo c) =>
        new[] { "Chipset", "PCH", "VRM" }.Any(w => c.Name.Contains(w, StringComparison.OrdinalIgnoreCase));

    /// <param name="allowSilent">With speeds known, whether a header reading 0 rpm may still be chosen by its name.</param>
    public static int AutoAssign(SelvaConfig cfg, IReadOnlyList<FanChannelInfo> channels, IReadOnlyDictionary<string, double?>? rpm = null, bool allowSilent = true)
    {
        var used = new HashSet<string>(cfg.Fans.Where(f => f.ChannelId is not null && channels.Any(c => c.Id == f.ChannelId)).Select(f => f.ChannelId!));
        bool knowRpm = rpm is not null && rpm.Values.Any(v => v is not null);
        bool Spin(FanChannelInfo c) => RpmOf(c) > 0;
        // Spinning, but not so fast that it is more likely a pump.
        bool CaseSpeed(FanChannelInfo c) => Spin(c) && RpmOf(c) <= PumpLikeRpm;
        double RpmOf(FanChannelInfo c) => rpm is not null && rpm.TryGetValue(c.Id, out var r) && r is { } v ? v : 0;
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
        static bool Board(FanChannelInfo c) => c.HardwareKind != HardwareKind.Gpu && !IsBuiltIn(c);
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
            // A 120 mm case fan rarely passes 3000 rpm; a pump often does.
            if (knowRpm && (Take(fan, c => IsPumpHeader(c) && Spin(c)) || Take(fan, c => IsCpuHeader(c) && Spin(c))
                            || Take(fan, c => Board(c) && RpmOf(c) > PumpLikeRpm))) continue;
            if (knowRpm && !allowSilent) continue;
            if (!Take(fan, IsPumpHeader)) Take(fan, IsCpuHeader);
        }

        foreach (var fan in Role(FanRole.RadiatorFan, FanRole.CpuCooler))
        {
            if (knowRpm && (Take(fan, c => IsCpuOpt(c) && CaseSpeed(c)) || Take(fan, c => IsCpuHeader(c) && CaseSpeed(c)))) continue;
            if (knowRpm && !allowSilent) continue;
            Take(fan, IsCpuOpt);
        }

        // Case fans: chassis/system headers in board order; front first, then rear, then top.
        foreach (var fan in Role(FanRole.Front, FanRole.Rear, FanRole.Top).OrderBy(f => f.Role switch { FanRole.Front => 0, FanRole.Rear => 1, _ => 2 }))
        {
            if (knowRpm && Take(fan, c => Board(c) && IsCase(c) && CaseSpeed(c))) continue;
            if (knowRpm && !allowSilent) continue;
            Take(fan, c => Board(c) && IsCase(c));
        }

        // Whatever is still free and spinning goes to a fan still without a header ("Fan Control #3" names),
        // but never a pump-fast header to a case fan: on a curve it could slow a pump down.
        if (knowRpm)
            foreach (var fan in cfg.Fans.Where(f => f.Role != FanRole.Gpu))
                Take(fan, c => Board(c) && (fan.Role == FanRole.Pump ? Spin(c) : CaseSpeed(c)));
        return assigned;
    }

    /// <summary>
    /// Frees every board fan whose header reads 0 rpm and assigns again, preferring headers that spin.
    /// Returns the fans whose header changed.
    /// </summary>
    public static List<(FanConfig Fan, string? From, string? To)> Reassign(SelvaConfig cfg, IReadOnlyList<FanChannelInfo> channels, IReadOnlyDictionary<string, double?> rpm)
    {
        var before = cfg.Fans.ToDictionary(f => f, f => f.ChannelId);
        cfg.PreviousChannels = cfg.Fans.ToDictionary(f => f.Position, f => f.ChannelId);
        foreach (var f in cfg.Fans)
            if (f.Role != FanRole.Gpu && f.ChannelId is { } id && !(rpm.TryGetValue(id, out var r) && r is > 0))
                f.ChannelId = null;
        AutoAssign(cfg, channels, rpm, allowSilent: false);
        Repair(cfg, channels, rpm, savePrevious: false);
        // A fan that found nothing better keeps its old header.
        foreach (var f in cfg.Fans)
            if (f.ChannelId is null && before[f] is { } old && !cfg.Fans.Any(o => o.ChannelId == old)) f.ChannelId = old;
        return cfg.Fans.Where(f => before[f] != f.ChannelId).Select(f => (f, before[f], f.ChannelId)).ToList();
    }

    /// <summary>
    /// Safety fixes applied on every start and after a reassignment:
    /// fans on board-integrated headers (chipset) go back to the BIOS, and a pump without a working
    /// header takes the pump-fast header (&gt; <see cref="PumpLikeRpm"/>) that a case fan was holding,
    /// preferring pump-named headers, then CPU_FAN. Returns a description of each change.
    /// </summary>
    public static List<string> Repair(SelvaConfig cfg, IReadOnlyList<FanChannelInfo> channels, IReadOnlyDictionary<string, double?> rpm, bool savePrevious = true)
    {
        var changes = new List<string>();
        var before = cfg.Fans.ToDictionary(f => f.Position, f => f.ChannelId);
        FanChannelInfo? Ch(string? id) => id is null ? null : channels.FirstOrDefault(c => c.Id == id);
        double R(FanChannelInfo c) => rpm.TryGetValue(c.Id, out var r) && r is { } v ? v : 0;
        bool knowRpm = rpm.Values.Any(v => v is not null);

        foreach (var f in cfg.Fans)
            // A fan the user created for it on purpose (role "Otro") is respected.
            if (f.Role != FanRole.Other && Ch(f.ChannelId) is { } c && IsBuiltIn(c))
            {
                f.ChannelId = null;
                changes.Add($"{f.Name} estaba en «{c.Name}», el ventilador propio de la placa: vuelve a la BIOS.");
            }

        if (knowRpm)
            foreach (var pump in cfg.Fans.Where(f => f.Role == FanRole.Pump))
            {
                if (Ch(pump.ChannelId) is { } cur && R(cur) > 0) continue;
                var cand = channels
                    .Where(c => c.HardwareKind != HardwareKind.Gpu && !IsBuiltIn(c) && R(c) > PumpLikeRpm)
                    .Where(c => cfg.Fans.FirstOrDefault(f => f.ChannelId == c.Id) is not { Role: FanRole.Pump })
                    .OrderByDescending(c => c.Name.Contains("pump", StringComparison.OrdinalIgnoreCase) || c.Name.Contains("aio", StringComparison.OrdinalIgnoreCase))
                    .ThenByDescending(c => c.Name.Contains("CPU Fan", StringComparison.OrdinalIgnoreCase) || c.Name.Contains("CPU_FAN", StringComparison.OrdinalIgnoreCase))
                    .ThenByDescending(R)
                    .FirstOrDefault();
                if (cand is null) continue;
                if (cfg.Fans.FirstOrDefault(f => f.ChannelId == cand.Id) is { } holder)
                {
                    holder.ChannelId = null;
                    changes.Add($"{holder.Name} soltó «{cand.Name}» ({R(cand):0} rpm), que gira como una bomba.");
                }
                pump.ChannelId = cand.Id;
                changes.Add($"{pump.Name} → «{cand.Name}».");
            }

        if (changes.Count > 0 && savePrevious) cfg.PreviousChannels = before;
        return changes;
    }

    /// <summary>Puts back the headers saved by the last <see cref="Reassign"/> or layout migration.</summary>
    public static bool Undo(SelvaConfig cfg)
    {
        if (cfg.PreviousChannels is not { } prev) return false;
        foreach (var f in cfg.Fans) f.ChannelId = prev.TryGetValue(f.Position, out var id) ? id : null;
        cfg.PreviousChannels = null;
        return true;
    }
}
