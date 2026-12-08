namespace Selva.Core.Config;

/// <summary>
/// First-run guess of which header drives which fan, from the names the board reports.
/// Generic Super I/O names ("Fan Control #3") carry no meaning, so those fans stay
/// unassigned and the user binds them with "Identificar".
/// </summary>
public static class ChannelMatcher
{
    public static int AutoAssign(SelvaConfig cfg, IReadOnlyList<FanChannelInfo> channels)
    {
        var used = new HashSet<string>(cfg.Fans.Where(f => f.ChannelId is not null && channels.Any(c => c.Id == f.ChannelId)).Select(f => f.ChannelId!));
        int assigned = 0;

        bool Take(FanConfig fan, Func<FanChannelInfo, bool> match)
        {
            if (fan.ChannelId is not null && channels.Any(c => c.Id == fan.ChannelId)) return false;
            var ch = channels.FirstOrDefault(c => !used.Contains(c.Id) && match(c));
            if (ch is null) return false;
            fan.ChannelId = ch.Id; used.Add(ch.Id); assigned++;
            return true;
        }

        static bool Has(FanChannelInfo c, params string[] words) => words.Any(w => c.Name.Contains(w, StringComparison.OrdinalIgnoreCase));

        foreach (var fan in cfg.Fans)
        {
            switch (fan.Role)
            {
                case FanRole.Gpu:
                    Take(fan, c => c.HardwareKind == HardwareKind.Gpu);
                    break;
                case FanRole.Pump:
                    Take(fan, c => Has(c, "pump", "aio", "w_pump", "bomba")) ;
                    if (fan.ChannelId is null) Take(fan, c => Has(c, "CPU Fan", "CPU_FAN") && !Has(c, "opt"));
                    break;
                case FanRole.RadiatorFan:
                case FanRole.CpuCooler:
                    Take(fan, c => Has(c, "CPU Optional", "CPU_OPT", "CPU Opt"));
                    break;
            }
        }
        // Case fans: chassis/system headers in board order; front first, then rear, then top.
        foreach (var role in new[] { FanRole.Front, FanRole.Rear, FanRole.Top })
            foreach (var fan in cfg.Fans.Where(f => f.Role == role))
                Take(fan, c => c.HardwareKind != HardwareKind.Gpu && Has(c, "Chassis", "System", "SYS_FAN", "Case"));
        return assigned;
    }
}
