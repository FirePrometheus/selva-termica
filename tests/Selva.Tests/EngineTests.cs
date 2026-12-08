using Selva.Core;
using Selva.Core.Config;
using Selva.Core.Engine;
using Selva.Core.Hardware;
using Selva.Core.Ipc;
using Xunit;

namespace Selva.Tests;

public class EngineTests
{
    [Fact]
    public void Auto_assigns_channels_by_name_on_first_run()
    {
        var sim = new SimulatedBackend();
        var info = sim.Open();
        var cfg = DefaultBuild.Create();
        ChannelMatcher.AutoAssign(cfg, info.Channels);
        string Name(string pos) => info.Channels.Single(c => c.Id == cfg.Fan(pos)!.ChannelId).Name;
        Assert.Equal("CPU Fan", Name("pump"));
        Assert.Equal("CPU Optional Fan", Name("front-1")); // radiator fan, upper front
        Assert.Equal("Chassis Fan #1", Name("front-3"));
        Assert.Equal("Chassis Fan #2", Name("top-1"));
        Assert.Equal("Chassis Fan #3", Name("top-2"));
        Assert.Equal("GPU Fan", Name("gpu"));
    }

    [Fact]
    public void Reads_only_due_classes_and_controls_fans()
    {
        var sim = new SimulatedBackend();
        using var eng = new SelvaEngine(sim, DefaultBuild.Create());
        var snaps = new List<Snapshot>();
        eng.SnapshotReady += snaps.Add;
        eng.TickMs = 50;
        eng.Start();
        SpinWait.SpinUntil(() => snaps.Count >= 1, 3000);
        var s = snaps[0];
        Assert.True(s.Simulated);
        Assert.Contains(s.Sensors, v => v.Id == "/sim/cpu/tctl" && v.Value > 20);
        var pump = s.Fans.Single(f => f.Role == FanRole.Pump);
        Assert.Equal(100, pump.Duty);
        var gpu = s.Fans.Single(f => f.Role == FanRole.Gpu);
        Assert.Equal(FanStatus.Auto, gpu.Status);
        Assert.False(sim.IsSoftware(gpu.ChannelId!));
        Assert.True(sim.IsSoftware(s.Fans.Single(f => f.Position == "front-1").ChannelId!));
    }

    [Fact]
    public void Dispose_hands_every_fan_back_to_the_bios()
    {
        var sim = new SimulatedBackend();
        var eng = new SelvaEngine(sim, DefaultBuild.Create()) { TickMs = 50 };
        Snapshot? first = null;
        eng.SnapshotReady += s => first ??= s;
        eng.Start();
        SpinWait.SpinUntil(() => first is not null, 3000);
        var ch = eng.Config.Fan("front-1")!.ChannelId!;
        Assert.True(sim.IsSoftware(ch));
        eng.Dispose();
        Assert.False(sim.IsSoftware(ch));
    }

    [Fact]
    public void Higher_fan_duty_cools_the_simulated_cpu()
    {
        double Run(double duty)
        {
            var sim = new SimulatedBackend(1) { ForcedLoad = 0.9 };
            var cfg = DefaultBuild.Create();
            foreach (var f in cfg.Fans.Where(f => f.Role != FanRole.Pump)) { f.Mode = FanMode.Fixed; f.FixedDuty = duty; f.MinDuty = 0; }
            var eng = new SelvaEngine(sim, cfg);
            eng.Start();
            var now = DateTime.UtcNow;
            eng.Dispose(); // stop the background loop; drive the model by hand
            sim.Open();
            foreach (var f in eng.Config.Fans) if (f.ChannelId is not null) sim.SetDuty(f.ChannelId, f.Role == FanRole.Pump ? 100 : duty);
            for (int i = 0; i < 120; i++) { Thread.Sleep(2); sim.Update(new[] { UpdateClass.Fast }); }
            return sim.Read("/sim/cpu/tctl")!.Value;
        }
        Assert.True(Run(100) < Run(25));
    }

    [Fact]
    public async Task Pipe_round_trip_between_service_and_app()
    {
        var pipe = "selva-test-" + Guid.NewGuid().ToString("N")[..8];
        using var eng = new SelvaEngine(new SimulatedBackend(), DefaultBuild.Create()) { TickMs = 50 };
        eng.Start();
        using var server = new PipeServer(eng, pipe);
        server.Start();

        await using var link = await PipeEngineLink.TryConnectAsync(3000, pipe);
        Assert.NotNull(link);
        Assert.Equal(6, link!.Machine.Channels.Count);

        var got = new TaskCompletionSource<Snapshot>();
        link.Snapshot += s => got.TrySetResult(s);
        var snap = await got.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.NotEmpty(snap.Fans);

        await link.SetSafeAsync(true);
        var safe = new TaskCompletionSource<Snapshot>();
        link.Snapshot += s => { if (s.SafeMode) safe.TrySetResult(s); };
        var s2 = await safe.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.All(s2.Fans.Where(f => f.ChannelId is not null), f => Assert.Equal(100, f.Duty));

        var cfg = link.Config;
        cfg.Fan("top-2")!.Name = "Techo 140";
        var changed = new TaskCompletionSource<SelvaConfig>();
        link.ConfigChanged += c => changed.TrySetResult(c);
        await link.SetConfigAsync(cfg);
        Assert.Equal("Techo 140", (await changed.Task.WaitAsync(TimeSpan.FromSeconds(5))).Fan("top-2")!.Name);
    }

    [Fact]
    public void Config_round_trips_and_survives_a_broken_file()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var path = Path.Combine(dir, "config.json");
        var cfg = DefaultBuild.Create();
        cfg.Fan("front-1")!.Curve.Points[0].D = 33;
        ConfigStore.Save(path, cfg);
        Assert.Equal(33, ConfigStore.Load(path).Fan("front-1")!.Curve.Points[0].D);
        File.WriteAllText(path, "{ not json");
        Assert.Equal(6, ConfigStore.Load(path).Fans.Count);
        Assert.True(File.Exists(path + ".broken"));
    }
}
