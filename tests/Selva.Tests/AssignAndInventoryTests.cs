using Selva.Core;
using Selva.Core.Config;
using Selva.Core.Specs;
using Xunit;

namespace Selva.Tests;

public class AssignAndInventoryTests
{
    // The headers an ASUS board with a Nuvoton NCT6798D reports, as seen on the user's PC.
    static List<FanChannelInfo> AsusHeaders() => new[]
    {
        "CPU Fan", "Chassis Fan #1", "Chassis Fan #2", "Chassis Fan #3", "Chassis Fan #4", "AIO Pump", "CPU Optional Fan",
    }.Select((n, i) => new FanChannelInfo($"/lpc/control/{i}", n, "Nuvoton NCT6798D", HardwareKind.SuperIo, $"/lpc/control/{i}/rpm"))
     .Append(new FanChannelInfo("/gpu/control/0", "GPU Fan", "NVIDIA GeForce GTX 970", HardwareKind.Gpu, "/gpu/control/0/rpm"))
     .ToList();

    static Dictionary<string, double?> Rpm(List<FanChannelInfo> ch, params (string Name, double Rpm)[] spinning) =>
        ch.ToDictionary(c => c.Id, c => (double?)(spinning.FirstOrDefault(s => s.Name == c.Name).Rpm));

    [Fact]
    public void Without_rpm_names_decide()
    {
        var cfg = DefaultBuild.Create();
        var ch = AsusHeaders();
        ChannelMatcher.AutoAssign(cfg, ch);
        Assert.Equal("AIO Pump", Name(cfg, "pump", ch));
        Assert.Equal("CPU Optional Fan", Name(cfg, "top-1", ch));
        Assert.Equal("Chassis Fan #3", Name(cfg, "rear-1", ch));
    }

    [Fact]
    public void Spinning_headers_win_over_names()
    {
        var cfg = DefaultBuild.Create();
        var ch = AsusHeaders();
        var rpm = Rpm(ch, ("CPU Fan", 2400), ("Chassis Fan #1", 1200), ("Chassis Fan #2", 1210), ("Chassis Fan #4", 900));
        ChannelMatcher.AutoAssign(cfg, ch, rpm);
        Assert.Equal("CPU Fan", Name(cfg, "pump", ch));          // AIO Pump header is empty
        Assert.Equal("Chassis Fan #4", Name(cfg, "rear-1", ch)); // #3 is empty
        Assert.Equal("GPU Fan", Name(cfg, "gpu", ch));
    }

    [Fact]
    public void Reassign_moves_only_fans_on_dead_headers_and_keeps_old_when_nothing_better()
    {
        var cfg = DefaultBuild.Create();
        var ch = AsusHeaders();
        ChannelMatcher.AutoAssign(cfg, ch); // the user's state: pump on AIO Pump, rear on #3, radiator on CPU_OPT
        var rpm = Rpm(ch, ("CPU Fan", 2400), ("Chassis Fan #1", 1200), ("Chassis Fan #2", 1210), ("Chassis Fan #5", 0), ("Chassis Fan #4", 900));
        var changes = ChannelMatcher.Reassign(cfg, ch, rpm);
        Assert.Equal("Chassis Fan #1", Name(cfg, "front-1", ch));
        Assert.Equal("CPU Fan", Name(cfg, "pump", ch));
        Assert.Equal("Chassis Fan #4", Name(cfg, "rear-1", ch));
        Assert.Equal("CPU Optional Fan", Name(cfg, "top-1", ch)); // nothing else spins: keeps its header
        Assert.Equal(2, changes.Count);
        Assert.Equal(cfg.Fans.Count(f => f.ChannelId is not null), cfg.Fans.Where(f => f.ChannelId is not null).Select(f => f.ChannelId).Distinct().Count());
    }

    [Fact]
    public void Detected_gpu_completes_the_one_typed_by_hand()
    {
        var comps = DefaultBuild.Create().Components;
        comps.Add(new ComponentSpec { Kind = "gpu", Model = "gtx 970" }.EnsureSchema());
        var detected = new List<DetectedPart>
        {
            new() { Kind = "gpu", Model = "NVIDIA GeForce GTX 970", Fields = { ["memoria"] = "4 GB" } },
            new() { Kind = "cpu", Model = "AMD Ryzen 5 3600 6-Core Processor", Fields = { ["socket"] = "AM4" } },
            new() { Kind = "storage", Model = "Samsung SSD 970 EVO Plus 500GB" },
            new() { Kind = "storage", Model = "Samsung SSD 970 EVO Plus 500GB" },
        };
        var r = InventoryMerger.Merge(comps, detected, SpecCatalog.Builtin);
        var gpu = Assert.Single(comps, c => c.Kind == "gpu");
        Assert.Equal("NVIDIA GeForce GTX 970", gpu.Model);
        Assert.Contains("gtx 970", gpu.Aliases);
        Assert.Equal("4 GB", gpu.Get("memoria"));            // detected beats the catalog's longer text
        Assert.Equal("145 W", gpu.Get("tdp"));               // from the catalog
        Assert.Equal(2, comps.Count(c => c.Kind == "storage"));
        Assert.Equal("AM4", comps.Single(c => c.Kind == "cpu").Get("socket"));
        Assert.Single(comps, c => c.Kind == "case");           // never touched
        Assert.Equal(3, r.Added);
    }

    [Fact]
    public void Manual_values_survive_detection()
    {
        var spec = new ComponentSpec { Kind = "gpu", Model = "NVIDIA GeForce GTX 970" }.EnsureSchema();
        spec.SetManual("memoria", "3,5 GB + 0,5 GB");
        var comps = new List<ComponentSpec> { spec };
        InventoryMerger.Merge(comps, new[] { new DetectedPart { Kind = "gpu", Model = "NVIDIA GeForce GTX 970", Fields = { ["memoria"] = "4 GB" } } });
        Assert.Equal("3,5 GB + 0,5 GB", spec.Get("memoria"));
    }

    static string? Name(SelvaConfig cfg, string pos, List<FanChannelInfo> ch) => ch.FirstOrDefault(c => c.Id == cfg.Fan(pos)!.ChannelId)?.Name;
}
