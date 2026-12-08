using System.Diagnostics;
using Selva.Core.Config;
using Selva.Core.Control;
using Selva.Core.Hardware;

namespace Selva.Core.Engine;

/// <summary>
/// The sampling and control loop. One thread reads only the hardware classes that are due,
/// runs the controller and applies duties; a second, independent thread is a watchdog that
/// hands every fan back to the BIOS if the loop stops making progress.
/// </summary>
public sealed class SelvaEngine : IDisposable
{
    readonly IHardwareBackend _hw;
    readonly FanController _ctl = new();
    readonly object _cfgLock = new();
    readonly Dictionary<UpdateClass, DateTime> _nextDue = new();
    readonly Dictionary<string, (float? min, float? max)> _minMax = new();
    readonly Dictionary<string, double?> _applied = new();
    readonly Process _self = Process.GetCurrentProcess();
    SelvaConfig _cfg;
    Thread? _loop, _watchdog;
    volatile bool _stop;
    long _heartbeatTicks = DateTime.UtcNow.Ticks;
    volatile bool _watchdogTripped;
    long _seq;
    DateTime _lastStep = DateTime.UtcNow, _lastReassert = DateTime.MinValue;
    TimeSpan _lastCpu; DateTime _lastCpuAt = DateTime.UtcNow; double _cpuPct;
    bool _safe;
    (string channel, DateTime until)? _identify;
    List<SensorInfo> _sensors = new();
    Dictionary<UpdateClass, HashSet<string>> _sensorClass = new();

    public MachineInfo Machine { get; private set; } = new();
    /// <summary>Changes made to the fan assignment at start, shown to the user for the first minute.</summary>
    readonly List<string> _startNotes = new();
    DateTime _startNotesUntil;
    public Snapshot? Last { get; private set; }
    public event Action<Snapshot>? SnapshotReady;
    public event Action<SelvaConfig>? ConfigChanged;
    /// <summary>Raised once the inventory (<see cref="MachineInfo.Detected"/>) has been read.</summary>
    public event Action<MachineInfo>? MachineChanged;
    public Action<SelvaConfig>? Persist { get; set; }
    /// <summary>Loop period. Sensor classes have their own, longer intervals.</summary>
    public int TickMs { get; set; } = 250;

    public SelvaEngine(IHardwareBackend hw, SelvaConfig cfg)
    {
        _hw = hw;
        _cfg = cfg.Sanitize();
    }

    public SelvaConfig Config { get { lock (_cfgLock) return _cfg.Clone(); } }
    public bool SafeMode => _safe;

    public void Start()
    {
        Machine = _hw.Open();
        _sensors = Machine.Sensors;
        _ctl.SetSensors(_sensors);
        _sensorClass = _sensors.GroupBy(s => ClassOf(s.HardwareKind)).ToDictionary(g => g.Key, g => g.Select(s => s.Id).ToHashSet());
        lock (_cfgLock)
        {
            var rpm = ReadChannelRpm(null);
            bool changed;
            if (_cfg.ReassignPending)
            {
                // After a layout migration: fans on headers that read 0 rpm move to headers that spin.
                ChannelMatcher.Reassign(_cfg, Machine.Channels, rpm);
                _cfg.ReassignPending = false;
                changed = true;
            }
            else changed = ChannelMatcher.AutoAssign(_cfg, Machine.Channels, rpm) > 0;
            // Every start: chipset headers back to the BIOS, and a pump left without a header gets the pump-fast one.
            if (ChannelMatcher.Repair(_cfg, Machine.Channels, rpm) is { Count: > 0 } fixes)
            {
                changed = true;
                _startNotes.AddRange(fixes);
            }
            if (changed) Persist?.Invoke(_cfg.Clone());
        }
        var now = DateTime.UtcNow;
        foreach (var c in Enum.GetValues<UpdateClass>()) _nextDue[c] = now;
        _stop = false;
        _loop = new Thread(Loop) { IsBackground = true, Name = "selva-loop", Priority = ThreadPriority.AboveNormal };
        _watchdog = new Thread(Watchdog) { IsBackground = true, Name = "selva-watchdog" };
        _startNotesUntil = DateTime.UtcNow.AddMinutes(2);
        _loop.Start(); _watchdog.Start();
        // WMI can take seconds: read the inventory only once fans are under control and clients can connect.
        _ = Task.Run(ReadInventory);
    }

    /// <summary>Tachometer of every header, assigned or not, so the app can show which ones are spinning.</summary>
    Dictionary<string, double?> ReadChannelRpm(Dictionary<string, float?>? values) =>
        Machine.Channels.ToDictionary(c => c.Id, c =>
            c.RpmSensorId is null ? null
            : values is not null && values.TryGetValue(c.RpmSensorId, out var v) ? (double?)v
            : (double?)_hw.Read(c.RpmSensorId));

    void ReadInventory()
    {
        List<DetectedPart> parts;
        try { parts = _hw.ReadInventory(); } catch { return; }
        if (_stop) return;
        Machine.Detected = parts;
        SelvaConfig? merged = null;
        lock (_cfgLock)
        {
            // First run only: add what the PC reports about itself (CPU, board, GPU, RAM, disks).
            if (!_cfg.InventoryMerged && parts.Count > 0 && !_hw.IsSimulated)
            {
                var next = _cfg.Clone();
                Specs.InventoryMerger.Merge(next.Components, parts, Specs.SpecCatalog.Builtin);
                next.InventoryMerged = true;
                _cfg = next;
                merged = next.Clone();
            }
        }
        MachineChanged?.Invoke(Machine);
        if (merged is not null) { Persist?.Invoke(merged); ConfigChanged?.Invoke(merged); }
    }

    public static UpdateClass ClassOf(HardwareKind k) => k switch
    {
        HardwareKind.Memory => UpdateClass.Medium,
        HardwareKind.Storage => UpdateClass.Slow,
        _ => UpdateClass.Fast
    };

    // ---- commands (thread-safe) ----

    public void UpdateConfig(SelvaConfig cfg)
    {
        cfg = cfg.Clone().Sanitize();
        lock (_cfgLock)
        {
            // Fans that left software control go back to the BIOS.
            foreach (var old in _cfg.Fans.Where(f => f.ChannelId is not null))
                if (!cfg.Fans.Any(f => f.ChannelId == old.ChannelId)) { _hw.Restore(old.ChannelId!); _applied.Remove(old.ChannelId!); }
            _cfg = cfg;
            _ctl.InvalidateSources();
        }
        Persist?.Invoke(cfg.Clone());
        ConfigChanged?.Invoke(cfg.Clone());
    }

    public void SetSafeMode(bool on) => _safe = on;

    public void Identify(string channelId, int seconds = 6) =>
        _identify = (channelId, DateTime.UtcNow.AddSeconds(Math.Clamp(seconds, 2, 20)));

    // ---- loop ----

    void Loop()
    {
        while (!_stop)
        {
            var started = DateTime.UtcNow;
            try { Step(started); Interlocked.Exchange(ref _heartbeatTicks, DateTime.UtcNow.Ticks); }
            catch (Exception ex) { Trace.WriteLine("selva: step failed: " + ex.Message); }
            var sleep = TickMs - (int)(DateTime.UtcNow - started).TotalMilliseconds;
            if (sleep > 0) Thread.Sleep(sleep);
        }
    }

    internal void Step(DateTime now)
    {
        SelvaConfig cfg; lock (_cfgLock) cfg = _cfg;
        var due = new List<UpdateClass>();
        foreach (var c in Enum.GetValues<UpdateClass>())
            if (now >= _nextDue[c])
            {
                due.Add(c);
                _nextDue[c] = now.AddMilliseconds(c switch { UpdateClass.Fast => cfg.Sampling.FastMs, UpdateClass.Medium => cfg.Sampling.MediumMs, _ => cfg.Sampling.SlowMs });
            }
        if (due.Count == 0) return; // nothing to read: no hardware access this tick

        _hw.Update(due);
        var values = new Dictionary<string, float?>(_sensors.Count);
        foreach (var s in _sensors) values[s.Id] = _hw.Read(s.Id);
        var rpm = ReadChannelRpm(values);

        var dt = Math.Clamp((now - _lastStep).TotalSeconds, 0.05, 5);
        _lastStep = now;
        if (_identify is { } id && now > id.until) _identify = null;

        var outp = _ctl.Step(new FanController.Input(cfg, values, rpm, now, dt, _safe, _identify?.channel));

        if (_watchdogTripped) _applied.Clear();
        // Re-assert every few seconds: some BIOSes take a header back after sleep.
        bool reassert = (now - _lastReassert).TotalSeconds > 5;
        if (reassert) _lastReassert = now;
        foreach (var cmd in outp.Commands)
        {
            _applied.TryGetValue(cmd.ChannelId, out var prev);
            if (cmd.Duty is { } d)
            {
                if (reassert || prev is null || Math.Abs(prev.Value - d) >= 0.5) { _hw.SetDuty(cmd.ChannelId, d); _applied[cmd.ChannelId] = d; }
            }
            else if (prev is not null || !_applied.ContainsKey(cmd.ChannelId)) { _hw.Restore(cmd.ChannelId); _applied[cmd.ChannelId] = null; }
        }

        // Channels left to the BIOS: show the duty the controller reports (channel id = its control sensor id).
        foreach (var f in outp.Fans)
            if (f.Duty < 0 && f.ChannelId is not null && values.TryGetValue(f.ChannelId, out var cv) && cv is { } c) f.Duty = Math.Round(c, 1);

        if (_startNotes.Count > 0 && now < _startNotesUntil) outp.Alerts.AddRange(_startNotes.Select(n => "Corregido al iniciar: " + n));
        if (_watchdogTripped) { outp.Alerts.Add("El watchdog devolvió los ventiladores a la BIOS tras un bloqueo; control restablecido."); _watchdogTripped = false; }

        var snap = new Snapshot
        {
            Seq = ++_seq, Time = DateTimeOffset.Now, Fans = outp.Fans, Alerts = outp.Alerts,
            SafeMode = _safe, Simulated = _hw.IsSimulated, Backend = _hw.Name, ChannelRpm = rpm,
        };
        foreach (var s in _sensors)
        {
            var v = values[s.Id];
            var mm = _minMax.TryGetValue(s.Id, out var x) ? x : (null, null);
            if (v is { } f && !float.IsNaN(f)) mm = (mm.min is null ? f : Math.Min(mm.min.Value, f), mm.max is null ? f : Math.Max(mm.max.Value, f));
            _minMax[s.Id] = mm;
            snap.Sensors.Add(new SensorValue { Id = s.Id, Value = v, Min = mm.min, Max = mm.max });
        }
        UpdateSelfUsage(now, snap);
        Last = snap;
        SnapshotReady?.Invoke(snap);
    }

    void UpdateSelfUsage(DateTime now, Snapshot snap)
    {
        if ((now - _lastCpuAt).TotalSeconds >= 2)
        {
            _self.Refresh();
            var cpu = _self.TotalProcessorTime;
            _cpuPct = (cpu - _lastCpu).TotalMilliseconds / (now - _lastCpuAt).TotalMilliseconds * 100;
            _lastCpu = cpu; _lastCpuAt = now;
        }
        snap.SelfCpuPercent = Math.Round(_cpuPct, 2);
        snap.SelfMemoryMb = Math.Round(_self.WorkingSet64 / 1048576.0, 1);
    }

    void Watchdog()
    {
        while (!_stop)
        {
            Thread.Sleep(1000);
            int limit; lock (_cfgLock) limit = _cfg.Safety.WatchdogSeconds;
            var age = DateTime.UtcNow - new DateTime(Interlocked.Read(ref _heartbeatTicks), DateTimeKind.Utc);
            if (age.TotalSeconds > limit && !_stop)
            {
                try { _hw.RestoreAll(); } catch { }
                _watchdogTripped = true; // the loop clears _applied itself, so every duty is re-sent

                Interlocked.Exchange(ref _heartbeatTicks, DateTime.UtcNow.Ticks);
            }
        }
    }

    public void Dispose()
    {
        _stop = true;
        _loop?.Join(2000);
        _watchdog?.Join(1500);
        try { _hw.RestoreAll(); } catch { }
        _hw.Dispose();
    }
}
