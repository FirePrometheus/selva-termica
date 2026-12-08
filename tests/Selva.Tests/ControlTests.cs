using Selva.Core;
using Selva.Core.Config;
using Selva.Core.Control;
using Xunit;

namespace Selva.Tests;

public class CurveTests
{
    [Fact]
    public void Interpolates_and_is_flat_beyond_ends()
    {
        var c = new FanCurve((30, 20), (60, 50), (80, 100));
        Assert.Equal(20, c.Evaluate(10));
        Assert.Equal(35, c.Evaluate(45), 3);
        Assert.Equal(75, c.Evaluate(70), 3);
        Assert.Equal(100, c.Evaluate(95));
    }

    [Fact]
    public void Normalize_sorts_clamps_and_dedupes()
    {
        var c = new FanCurve((80, 150), (30, -5), (30, 10)).Normalize();
        Assert.Equal(new[] { 30.0, 80.0 }, c.Points.Select(p => p.T));
        Assert.Equal(10, c.Points[0].D);
        Assert.Equal(100, c.Points[1].D);
    }

    [Fact]
    public void Empty_curve_fails_safe_to_full_speed() => Assert.Equal(100, new FanCurve().Evaluate(40));
}

public class ControllerTests
{
    static readonly List<SensorInfo> Sensors = new()
    {
        new("cpu", "Tctl/Tdie", "CPU", HardwareKind.Cpu, SensorKind.Temperature),
        new("gpu", "GPU Core", "GPU", HardwareKind.Gpu, SensorKind.Temperature),
    };

    static SelvaConfig Cfg(Action<FanConfig>? tweak = null)
    {
        var f = new FanConfig { Position = "f", Name = "Fan", Role = FanRole.Front, ChannelId = "ch", SourceSensors = { SensorAlias.Cpu },
            Curve = new FanCurve((30, 20), (80, 100)), MinDuty = 20, Hysteresis = 3, RampUp = 100, RampDown = 100, SmoothingSeconds = 0 };
        tweak?.Invoke(f);
        // Each test isolates one behaviour: smoothing and the sustained-critical delay have their own tests.
        var cfg = new SelvaConfig { Fans = { f } };
        cfg.Safety.CriticalSeconds = 0;
        return cfg.Sanitize();
    }

    static (FanController ctl, Func<double, double, bool, FanController.Output> step) Make(SelvaConfig cfg, double? rpm = 1000)
    {
        var ctl = new FanController();
        ctl.SetSensors(Sensors);
        var now = new DateTime(2026, 1, 1);
        return (ctl, (cpu, dt, safe) =>
        {
            now = now.AddSeconds(dt);
            return ctl.Step(new(cfg, new Dictionary<string, float?> { ["cpu"] = (float)cpu, ["gpu"] = 40f },
                new Dictionary<string, double?> { ["ch"] = rpm }, now, dt, safe, null));
        });
    }

    [Fact]
    public void Follows_curve()
    {
        var (_, step) = Make(Cfg());
        Assert.Equal(60, step(55, 1, false).Commands[0].Duty);
    }

    [Fact]
    public void Hysteresis_holds_small_drops_and_follows_large_ones()
    {
        var (_, step) = Make(Cfg());
        Assert.Equal(60, step(55, 1, false).Commands[0].Duty);
        Assert.Equal(60, step(53, 1, false).Commands[0].Duty);   // within 3 °C: hold
        Assert.Equal(52, step(50, 1, false).Commands[0].Duty);   // 5 °C drop: follow
        Assert.Equal(68, step(60, 1, false).Commands[0].Duty);   // rises follow at once
    }

    [Fact]
    public void Ramp_limits_change_per_second()
    {
        var (_, step) = Make(Cfg(f => { f.RampUp = 10; f.RampDown = 4; }));
        Assert.Equal(20, step(30, 1, false).Commands[0].Duty);
        Assert.Equal(30, step(80, 1, false).Commands[0].Duty);
        Assert.Equal(40, step(80, 1, false).Commands[0].Duty);
        Assert.Equal(36, step(30, 1, false).Commands[0].Duty);
    }

    [Fact]
    public void Minimum_duty_is_respected()
    {
        var (_, step) = Make(Cfg(f => { f.Curve = new FanCurve((30, 0), (80, 100)); f.MinDuty = 25; }));
        Assert.Equal(25, step(30, 1, false).Commands[0].Duty);
    }

    [Fact]
    public void Zero_rpm_stops_then_kick_starts()
    {
        var (_, step) = Make(Cfg(f => { f.Curve = new FanCurve((40, 0), (41, 30), (80, 100)); f.AllowZero = true; f.MinDuty = 30; }));
        var o = step(35, 1, false);
        Assert.Equal(0, o.Commands[0].Duty);
        Assert.Equal(FanStatus.Stopped, o.Fans[0].Status);
        o = step(50, 1, false);
        Assert.Equal(60, o.Commands[0].Duty); // kick-start duty
        Assert.Equal(FanStatus.KickStart, o.Fans[0].Status);
        o = step(50, 3, false);
        Assert.True(o.Commands[0].Duty < 60);
    }

    [Fact]
    public void Pump_is_locked_at_full_speed_whatever_the_curve()
    {
        var (_, step) = Make(Cfg(f => { f.Role = FanRole.Pump; f.Mode = FanMode.Curve; f.Curve = new FanCurve((30, 10)); f.AllowZero = true; }));
        Assert.Equal(100, step(30, 1, false).Commands[0].Duty);
    }

    [Fact]
    public void Smoothing_ignores_a_one_second_ryzen_spike()
    {
        // What the user's 3600X did: 72 °C, one sample at 82.5 °C, back to 72 °C.
        var (_, step) = Make(Cfg(f => f.SmoothingSeconds = 6));
        for (int i = 0; i < 10; i++) step(72, 1, false);
        var steady = step(72, 1, false).Commands[0].Duty!.Value;
        var spike = step(82.5, 1, false).Commands[0].Duty!.Value;
        Assert.True(spike - steady < 4, $"{steady} -> {spike}");      // without smoothing it would jump ~17 points
        for (int i = 0; i < 30; i++) step(82.5, 1, false);
        Assert.Equal(100, step(82.5, 1, false).Commands[0].Duty);       // a sustained rise is still followed
    }

    [Fact]
    public void Critical_needs_to_hold_for_a_few_seconds()
    {
        var cfg = Cfg(f => { f.Mode = FanMode.Fixed; f.FixedDuty = 30; });
        cfg.Safety.CriticalSeconds = 3;
        var (_, step) = Make(cfg);
        Assert.Equal(30, step(96, 1, false).Commands[0].Duty);          // a spike
        Assert.Equal(30, step(70, 1, false).Commands[0].Duty);
        step(96, 1, false); step(96, 1, false); step(96, 1, false);
        var o = step(96, 1, false);
        Assert.Equal(100, o.Commands[0].Duty);
        Assert.NotEmpty(o.Alerts);
    }

    [Fact]
    public void Critical_temperature_overrides_everything()
    {
        var (_, step) = Make(Cfg(f => { f.Mode = FanMode.Fixed; f.FixedDuty = 30; }));
        var o = step(96, 1, false);
        Assert.Equal(100, o.Commands[0].Duty);
        Assert.Equal(FanStatus.Override, o.Fans[0].Status);
        Assert.NotEmpty(o.Alerts);
    }

    [Fact]
    public void Safe_mode_runs_full_speed_and_auto_hands_back_to_bios()
    {
        var (_, step) = Make(Cfg());
        Assert.Equal(100, step(40, 1, true).Commands[0].Duty);
        var (_, step2) = Make(Cfg(f => f.Mode = FanMode.Auto));
        Assert.Null(step2(40, 1, false).Commands[0].Duty);
    }

    [Fact]
    public void Lost_source_sensor_fails_safe()
    {
        var cfg = Cfg(f => f.SourceSensors = new() { "missing" });
        var ctl = new FanController(); ctl.SetSensors(Sensors);
        var o = ctl.Step(new(cfg, new Dictionary<string, float?>(), new Dictionary<string, double?>(), DateTime.UtcNow, 1, false, null));
        Assert.Equal(100, o.Commands[0].Duty);
        Assert.Equal(FanStatus.SensorLost, o.Fans[0].Status);
    }

    [Fact]
    public void Stalled_fan_is_reported_after_the_fault_delay()
    {
        var (_, step) = Make(Cfg(f => f.Mode = FanMode.Fixed), rpm: 0);
        for (int i = 0; i < 5; i++) Assert.NotEqual(FanStatus.Fault, step(40, 1, false).Fans[0].Status);
        var o = step(40, 2, false);
        Assert.Equal(FanStatus.Fault, o.Fans[0].Status);
        Assert.Contains(o.Alerts, a => a.Contains("0 rpm"));
    }

    [Fact]
    public void Front_fans_follow_the_hotter_of_cpu_and_gpu()
    {
        var cfg = Cfg(f => f.SourceSensors = new() { SensorAlias.Cpu, SensorAlias.Gpu });
        var ctl = new FanController(); ctl.SetSensors(Sensors);
        var o = ctl.Step(new(cfg, new Dictionary<string, float?> { ["cpu"] = 40, ["gpu"] = 70 }, new Dictionary<string, double?>(), DateTime.UtcNow, 1, false, null));
        Assert.Equal(70, o.Fans[0].SourceTemp);
    }

    [Fact]
    public void Identify_spins_one_fan_and_keeps_pump_at_full()
    {
        var cfg = new SelvaConfig
        {
            Fans =
            {
                new FanConfig { Position = "a", ChannelId = "a", Role = FanRole.Front, SourceSensors = { "cpu" } },
                new FanConfig { Position = "p", ChannelId = "p", Role = FanRole.Pump, Mode = FanMode.Fixed, FixedDuty = 100 },
                new FanConfig { Position = "b", ChannelId = "b", Role = FanRole.Rear, SourceSensors = { "cpu" } },
            }
        }.Sanitize();
        var ctl = new FanController(); ctl.SetSensors(Sensors);
        var o = ctl.Step(new(cfg, new Dictionary<string, float?> { ["cpu"] = 40 }, new Dictionary<string, double?>(), DateTime.UtcNow, 1, false, "b"));
        Assert.Equal(20, o.Commands.Single(c => c.ChannelId == "a").Duty);
        Assert.Equal(100, o.Commands.Single(c => c.ChannelId == "p").Duty);
        Assert.Equal(100, o.Commands.Single(c => c.ChannelId == "b").Duty);
    }

    [Fact]
    public void Sanitize_forces_pump_minimum_and_clamps_limits()
    {
        var cfg = new SelvaConfig { Fans = { new FanConfig { Role = FanRole.Pump, MinDuty = 10, AllowZero = true } } };
        cfg.Safety.CriticalCpu = 200;
        cfg.Sanitize();
        Assert.Equal(100, cfg.Fans[0].MinDuty);
        Assert.False(cfg.Fans[0].AllowZero);
        Assert.Equal(105, cfg.Safety.CriticalCpu);
    }
}
