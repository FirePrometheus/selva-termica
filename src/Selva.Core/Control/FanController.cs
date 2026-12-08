using Selva.Core.Config;

namespace Selva.Core.Control;

/// <summary>What the engine must do with one channel this cycle. <c>Duty == null</c> hands the channel back to the BIOS/driver.</summary>
public readonly record struct FanCommand(string ChannelId, double? Duty);

/// <summary>
/// Pure control logic, no hardware access: curve, hysteresis, ramp, minimum duty, zero-rpm with
/// kick-start, pump lock, critical override, safe mode, identification and fault detection.
/// </summary>
public sealed class FanController
{
    sealed class State
    {
        public double? Duty;           // last commanded duty; null = BIOS/auto
        public double? EffTemp;        // temperature the curve was last evaluated at (hysteresis)
        public double? Smoothed;       // moving average of the source temperature
        public DateTime KickUntil;
        public DateTime? ZeroRpmSince;
    }

    readonly Dictionary<string, State> _state = new();
    DateTime? _hotSince;               // since when the critical temperature holds
    IReadOnlyList<SensorInfo> _sensors = Array.Empty<SensorInfo>();
    readonly Dictionary<string, List<string>> _resolved = new();
    List<string> _cpuTemps = new(), _gpuTemps = new();

    public void SetSensors(IReadOnlyList<SensorInfo> sensors)
    {
        _sensors = sensors;
        _resolved.Clear();
        _cpuTemps = sensors.Where(s => s.Kind == SensorKind.Temperature && s.HardwareKind == HardwareKind.Cpu).Select(s => s.Id).ToList();
        _gpuTemps = sensors.Where(s => s.Kind == SensorKind.Temperature && s.HardwareKind == HardwareKind.Gpu).Select(s => s.Id).ToList();
    }

    public void Reset() => _state.Clear();

    public sealed record Input(
        SelvaConfig Config,
        IReadOnlyDictionary<string, float?> Values,
        IReadOnlyDictionary<string, double?> ChannelRpm,
        DateTime Now,
        double Dt,
        bool SafeMode,
        string? IdentifyChannel);

    public sealed record Output(List<FanCommand> Commands, List<FanState> Fans, List<string> Alerts);

    public Output Step(Input inp)
    {
        var cfg = inp.Config;
        var commands = new List<FanCommand>();
        var fans = new List<FanState>();
        var alerts = new List<string>();

        double? cpuMax = Max(_cpuTemps, inp.Values), gpuMax = Max(_gpuTemps, inp.Values);
        bool hot = (cpuMax ?? 0) >= cfg.Safety.CriticalCpu || (gpuMax ?? 0) >= cfg.Safety.CriticalGpu;
        _hotSince = hot ? _hotSince ?? inp.Now : null;
        // Sustained, not a one-second spike: CPUs protect themselves at TjMax, the fans need not jump on every blip.
        bool critical = hot && (inp.Now - _hotSince!.Value).TotalSeconds >= cfg.Safety.CriticalSeconds;
        if (critical) alerts.Add($"Temperatura crítica (CPU {Fmt(cpuMax)}, GPU {Fmt(gpuMax)}): todos los ventiladores al 100 %.");
        if (inp.SafeMode) alerts.Add("Modo seguro activo: todos los ventiladores al 100 %.");

        foreach (var fan in cfg.Fans)
        {
            var fs = new FanState { Position = fan.Position, Name = fan.Name, Role = fan.Role, ChannelId = fan.ChannelId };
            fans.Add(fs);
            if (string.IsNullOrEmpty(fan.ChannelId)) { fs.Status = FanStatus.Unassigned; continue; }

            var st = _state.TryGetValue(fan.ChannelId, out var s) ? s : _state[fan.ChannelId] = new State();
            fs.Rpm = inp.ChannelRpm.TryGetValue(fan.ChannelId, out var r) ? r : null;
            var raw = SourceTemp(fan, inp.Values);
            double? temp = raw;
            if (raw is { } rv)
            {
                // Exponential moving average with time constant SmoothingSeconds.
                if (st.Smoothed is { } prevT && fan.SmoothingSeconds > 0)
                    temp = st.Smoothed = prevT + (rv - prevT) * (1 - Math.Exp(-inp.Dt / fan.SmoothingSeconds));
                else st.Smoothed = rv;
            }
            fs.SourceTemp = temp;

            double? target;
            bool immediate = false;
            FanStatus status = FanStatus.Ok;

            if (inp.IdentifyChannel is not null)
            {
                // Make the identified fan obvious: it at full speed, the rest low (never the pump).
                target = fan.ChannelId == inp.IdentifyChannel || fan.Role == FanRole.Pump ? 100 : fan.Role == FanRole.Gpu ? 30 : 20;
                immediate = true;
                status = fan.ChannelId == inp.IdentifyChannel ? FanStatus.Identify : FanStatus.Override;
            }
            else if (inp.SafeMode || critical)
            {
                target = 100; immediate = true; status = FanStatus.Override;
            }
            else if (fan.Role == FanRole.Pump)
            {
                target = Math.Max(cfg.Safety.PumpMinDuty, fan.Mode == FanMode.Fixed ? fan.FixedDuty : 100);
                immediate = true;
            }
            else if (fan.Mode == FanMode.Auto)
            {
                target = null; status = FanStatus.Auto;
            }
            else if (fan.Mode == FanMode.Fixed)
            {
                target = fan.FixedDuty;
            }
            else if (temp is null)
            {
                target = 100; immediate = true; status = FanStatus.SensorLost;
                alerts.Add($"{fan.Name}: su sensor de referencia no responde; ventilador al 100 %.");
            }
            else
            {
                // Hysteresis: follow rises at once, follow falls only once they exceed the band.
                double eff = temp.Value;
                if (st.EffTemp is { } last && eff < last && eff > last - fan.Hysteresis) eff = last;
                st.EffTemp = eff;
                target = fan.Curve.Evaluate(eff);
            }

            if (target is { } t && status is FanStatus.Ok)
            {
                // Minimum duty, zero-rpm and ramp limits.
                bool wantStop = fan.AllowZero && t <= 0.5;
                if (!wantStop) t = Math.Max(t, fan.MinDuty);
                if (st.Duty is { } prev && prev > 0.5 && !immediate)
                {
                    if (wantStop)
                        t = prev - fan.RampDown * inp.Dt <= fan.MinDuty ? 0 : prev - fan.RampDown * inp.Dt;
                    else
                        t = Math.Max(fan.MinDuty, Math.Clamp(t, prev - fan.RampDown * inp.Dt, prev + fan.RampUp * inp.Dt));
                }
                else if (wantStop) t = 0;
                // Kick-start: many fans do not spin up from 0 at low PWM.
                if (t > 0 && (st.Duty ?? 1) <= 0.5) st.KickUntil = inp.Now.AddSeconds(cfg.Safety.KickStartSeconds);
                if (t > 0 && inp.Now < st.KickUntil) { t = Math.Max(t, cfg.Safety.KickStartDuty); status = FanStatus.KickStart; }
                if (t <= 0.5) { t = 0; status = FanStatus.Stopped; }
                target = t;
            }

            if (target is { } final) target = Math.Round(Math.Clamp(final, 0, 100), 1);
            st.Duty = target;
            fs.Duty = target ?? (fs.Rpm is > 0 ? double.NaN : 0);
            fs.Status = status;
            commands.Add(new FanCommand(fan.ChannelId, target));

            // Fault: driven hard, reports nothing.
            if (target is >= 0 && target >= cfg.Safety.FaultMinDuty && fs.Rpm is { } rpm && rpm < 1 && fan.Role != FanRole.Gpu)
            {
                st.ZeroRpmSince ??= inp.Now;
                if ((inp.Now - st.ZeroRpmSince.Value).TotalSeconds >= cfg.Safety.FaultSeconds)
                {
                    fs.Status = FanStatus.Fault;
                    alerts.Add(fan.Role == FanRole.Pump
                        ? $"{fan.Name}: 0 rpm con la bomba al {target:0} %. Revisa la conexión de la bomba."
                        : $"{fan.Name}: 0 rpm con {target:0} % de duty. ¿Ventilador desconectado o detenido?");
                }
            }
            else st.ZeroRpmSince = null;
        }
        foreach (var f in fans.Where(f => double.IsNaN(f.Duty))) f.Duty = -1; // -1 = controlled by BIOS, value unknown
        return new Output(commands, fans, alerts);
    }

    double? SourceTemp(FanConfig fan, IReadOnlyDictionary<string, float?> values)
    {
        var key = fan.Position;
        if (!_resolved.TryGetValue(key, out var ids) || ids.Count != fan.SourceSensors.Count)
        {
            ids = fan.SourceSensors.Select(x => SensorAlias.Resolve(x, _sensors)).Where(x => x is not null).Select(x => x!).ToList();
            _resolved[key] = ids;
        }
        var vals = ids.Select(i => values.TryGetValue(i, out var v) ? v : null).Where(v => v is not null && !float.IsNaN(v.Value)).Select(v => (double)v!.Value).ToList();
        if (vals.Count == 0) return null;
        return fan.SourceMode == SourceMode.Average ? vals.Average() : vals.Max();
    }

    /// <summary>Call after the fan's sources change so aliases are resolved again.</summary>
    public void InvalidateSources() => _resolved.Clear();

    static double? Max(List<string> ids, IReadOnlyDictionary<string, float?> v)
    {
        double? m = null;
        foreach (var id in ids) if (v.TryGetValue(id, out var x) && x is { } f && !float.IsNaN(f) && f > 0 && f < 150) m = m is null ? f : Math.Max(m.Value, f);
        return m;
    }

    static string Fmt(double? t) => t is null ? "—" : $"{t:0} °C";
}
