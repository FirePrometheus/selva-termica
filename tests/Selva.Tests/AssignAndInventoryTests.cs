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
        Assert.Equal("CPU Optional Fan", Name(cfg, "front-1", ch));
        Assert.Equal("Chassis Fan #1", Name(cfg, "front-3", ch));
        Assert.Equal("Chassis Fan #2", Name(cfg, "top-1", ch));
        Assert.Equal("Chassis Fan #3", Name(cfg, "top-2", ch));
    }

    [Fact]
    public void Spinning_headers_win_over_names()
    {
        var cfg = DefaultBuild.Create();
        var ch = AsusHeaders();
        var rpm = Rpm(ch, ("CPU Fan", 2400), ("Chassis Fan #1", 1200), ("Chassis Fan #2", 1210), ("Chassis Fan #4", 900));
        ChannelMatcher.AutoAssign(cfg, ch, rpm);
        Assert.Equal("CPU Fan", Name(cfg, "pump", ch));             // AIO Pump header is empty
        Assert.Equal("Chassis Fan #4", Name(cfg, "top-2", ch));     // #3 is empty
        Assert.Equal("GPU Fan", Name(cfg, "gpu", ch));
    }

    /// <summary>The user's 0.2.0 config: v1 layout, rear on #3, radiator on CPU_OPT and pump on AIO Pump, all at 0 rpm.</summary>
    static SelvaConfig V1UserConfig(List<FanChannelInfo> ch)
    {
        var cfg = new SelvaConfig
        {
            Version = 1, ActiveProfile = "Rendimiento",
            Fans =
            {
                new() { Position = "front-1", Name = "Frontal superior", Role = FanRole.Front, ChannelId = Id(ch, "Chassis Fan #1") },
                new() { Position = "front-2", Name = "Frontal inferior", Role = FanRole.Front, ChannelId = Id(ch, "Chassis Fan #2") },
                new() { Position = "rear-1", Name = "Trasero", Role = FanRole.Rear, ChannelId = Id(ch, "Chassis Fan #3") },
                new() { Position = "top-1", Name = "Radiador H55", Role = FanRole.RadiatorFan, ChannelId = Id(ch, "CPU Optional Fan") },
                new() { Position = "pump", Name = "Bomba H55", Role = FanRole.Pump, Mode = FanMode.Fixed, FixedDuty = 100, ChannelId = Id(ch, "AIO Pump") },
                new() { Position = "gpu", Name = "Ventiladores GPU", Role = FanRole.Gpu, Mode = FanMode.Curve, ChannelId = Id(ch, "GPU Fan") },
            },
        };
        cfg.Components.Add(new Selva.Core.Specs.ComponentSpec { Kind = "gpu", Model = "gtx 970" });
        return cfg;
    }

    [Fact]
    public void V1_layout_becomes_the_real_one_and_moves_dead_headers()
    {
        var ch = AsusHeaders();
        var cfg = V1UserConfig(ch);
        Assert.True(ConfigMigration.Apply(cfg));
        Assert.Equal(ConfigMigration.Current, cfg.Version);
        Assert.Equal(new[] { "front-1", "front-3", "top-1", "top-2", "pump", "gpu" }, cfg.Fans.Select(f => f.Position));
        Assert.Equal(FanRole.RadiatorFan, cfg.Fan("front-1")!.Role);
        Assert.Equal("Chassis Fan #1", Name(cfg, "front-1", ch));   // the header of the old "Frontal superior"
        Assert.Equal("Chassis Fan #2", Name(cfg, "front-3", ch));
        Assert.Null(cfg.Fan("top-1")!.ChannelId);
        Assert.Equal(FanMode.Curve, cfg.Fan("gpu")!.Mode);           // user's choice kept
        Assert.Equal("Rendimiento", cfg.ActiveProfile);
        Assert.Contains("top-2", cfg.Profiles.Single(p => p.Name == "Rendimiento").Curves.Keys);
        Assert.Single(cfg.Components);
        Assert.True(cfg.ReassignPending);

        // Next start with real speeds: roof fans and pump go to the headers that spin.
        var rpm = Rpm(ch, ("CPU Fan", 2400), ("Chassis Fan #1", 1577), ("Chassis Fan #2", 1577), ("Chassis Fan #4", 1100), ("Chassis Fan #5", 0));
        ChannelMatcher.Reassign(cfg, ch, rpm);
        Assert.Equal("CPU Fan", Name(cfg, "pump", ch));
        Assert.Equal("Chassis Fan #1", Name(cfg, "front-1", ch));
        Assert.Equal("Chassis Fan #4", Name(cfg, "top-1", ch));
        Assert.Equal(cfg.Fans.Count(f => f.ChannelId is not null), cfg.Fans.Where(f => f.ChannelId is not null).Select(f => f.ChannelId).Distinct().Count());
    }

    [Fact]
    public void Edited_v1_layout_is_left_alone()
    {
        var ch = AsusHeaders();
        var cfg = V1UserConfig(ch);
        cfg.Fan("rear-1")!.Name = "Mi trasero";
        Assert.True(ConfigMigration.Apply(cfg));
        Assert.Contains(cfg.Fans, f => f.Position == "rear-1");
        Assert.False(cfg.ReassignPending);
    }

    [Fact]
    public void Pump_fast_header_never_goes_to_a_case_fan_and_reassign_can_be_undone()
    {
        var ch = AsusHeaders();
        var cfg = V1UserConfig(ch);
        ConfigMigration.Apply(cfg);
        var before = cfg.Fans.ToDictionary(f => f.Position, f => f.ChannelId);
        // What 0.3.0 saw on the user's PC: four board headers spinning, two of them very fast.
        var rpm = Rpm(ch, ("Chassis Fan #1", 1475), ("Chassis Fan #2", 1479), ("CPU Fan", 5672), ("Chassis Fan #4", 4232));
        ChannelMatcher.Reassign(cfg, ch, rpm);
        Assert.Equal("CPU Fan", Name(cfg, "pump", ch));
        Assert.Null(cfg.Fan("top-1")!.ChannelId);   // 4232 rpm is not a 120 mm roof fan: left for the user to identify
        Assert.Null(cfg.Fan("top-2")!.ChannelId);
        Assert.True(ChannelMatcher.Undo(cfg));
        Assert.Equal(before, cfg.Fans.ToDictionary(f => f.Position, f => f.ChannelId));
        Assert.Null(cfg.PreviousChannels);
    }

    [Fact]
    public void Simulator_parts_are_removed_and_detection_runs_again()
    {
        var cfg = DefaultBuild.Create();
        cfg.Version = 2; cfg.InventoryMerged = true;
        InventoryMerger.Merge(cfg.Components, new[]
        {
            new DetectedPart { Kind = "cpu", Model = "AMD Ryzen 5 3600 6-Core Processor", Fields = { ["socket"] = "AM4" } },
            new DetectedPart { Kind = "memory", Model = "Kingston KHX3200C16D4/8GX", Fields = { ["tipo"] = "DDR4" } },
            new DetectedPart { Kind = "gpu", Model = "NVIDIA GeForce GTX 970", Fields = { ["memoria"] = "4 GB" } },
        }, SpecCatalog.Builtin);
        Assert.True(ConfigMigration.Apply(cfg));
        Assert.DoesNotContain(cfg.Components, c => c.Kind is "cpu" or "memory");
        Assert.Contains(cfg.Components, c => c.Model == "NVIDIA GeForce GTX 970"); // real for this user, and has catalog data
        Assert.False(cfg.InventoryMerged);
    }

    [Fact]
    public void Chipset_fan_goes_back_to_bios_and_pump_takes_cpu_fan()
    {
        // The user's 0.4.0 state, X570 board: case fans holding CPU_FAN (the pump) and the chipset fan.
        var ch = AsusHeaders();
        ch.Insert(7, new FanChannelInfo("/lpc/control/7", "Chipset Fan", "Nuvoton NCT6798D", HardwareKind.SuperIo, "/lpc/control/7/rpm"));
        var cfg = DefaultBuild.Create();
        cfg.Fan("front-1")!.ChannelId = Id(ch, "Chassis Fan #1");
        cfg.Fan("front-3")!.ChannelId = Id(ch, "Chassis Fan #2");
        cfg.Fan("top-1")!.ChannelId = Id(ch, "Chipset Fan");
        cfg.Fan("top-2")!.ChannelId = Id(ch, "CPU Fan");
        cfg.Fan("pump")!.ChannelId = null;
        var rpm = Rpm(ch, ("CPU Fan", 5696), ("Chassis Fan #1", 1503), ("Chassis Fan #2", 1539), ("Chipset Fan", 4327));

        var fixes = ChannelMatcher.Repair(cfg, ch, rpm);
        Assert.Equal("CPU Fan", Name(cfg, "pump", ch));
        Assert.Null(cfg.Fan("top-1")!.ChannelId);
        Assert.Null(cfg.Fan("top-2")!.ChannelId);
        Assert.Equal("Chassis Fan #1", Name(cfg, "front-1", ch));
        Assert.Equal(3, fixes.Count);
        Assert.Empty(ChannelMatcher.Repair(cfg, ch, rpm)); // idempotent

        // And a reassignment never hands the chipset fan to a roof fan.
        ChannelMatcher.Reassign(cfg, ch, rpm);
        Assert.DoesNotContain(cfg.Fans, f => f.ChannelId == Id(ch, "Chipset Fan"));
    }

    static string Id(List<FanChannelInfo> ch, string name) => ch.Single(c => c.Name == name).Id;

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
