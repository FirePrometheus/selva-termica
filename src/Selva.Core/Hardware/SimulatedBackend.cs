namespace Selva.Core.Hardware;

/// <summary>
/// A small thermal model of the default build (H200 TG RGB, two front fans, one rear, H55 at the top):
/// heat comes from CPU/GPU load and leaves faster the harder the fans blow. Used for the demo mode,
/// for tests and for running the service on a machine without supported hardware.
/// </summary>
public sealed class SimulatedBackend : IHardwareBackend
{
    sealed class Ch { public string Id = ""; public string Name = ""; public HardwareKind Hw; public string Rpm = ""; public double MaxRpm; public double Duty = 50; public bool Software; public double AutoDuty = 45; }

    readonly Random _rnd;
    readonly Dictionary<string, float?> _v = new();
    readonly List<Ch> _ch = new();
    readonly object _lock = new();
    double _cpuLoad = .25, _gpuLoad = .15;
    DateTime _last = DateTime.UtcNow;
    double _t;

    public string Name => "Simulación";
    public bool IsSimulated => true;

    /// <summary>Optional external load (0–1) for tests and the "Simular carga" button.</summary>
    public double? ForcedLoad { get; set; }
    public bool BreakFan { get; set; }

    public SimulatedBackend(int seed = 7) => _rnd = new Random(seed);

    public MachineInfo Open()
    {
        var s = new List<SensorInfo>
        {
            new("/sim/cpu/tctl", "Tctl/Tdie", "AMD Ryzen 5 5600X", HardwareKind.Cpu, SensorKind.Temperature),
            new("/sim/cpu/ccd1", "CCD1 (Tdie)", "AMD Ryzen 5 5600X", HardwareKind.Cpu, SensorKind.Temperature),
            new("/sim/cpu/load", "CPU Total", "AMD Ryzen 5 5600X", HardwareKind.Cpu, SensorKind.Load),
            new("/sim/cpu/power", "Package", "AMD Ryzen 5 5600X", HardwareKind.Cpu, SensorKind.Power),
            new("/sim/gpu/core", "GPU Core", "NVIDIA GeForce GTX 970", HardwareKind.Gpu, SensorKind.Temperature),
            new("/sim/gpu/load", "GPU Core", "NVIDIA GeForce GTX 970", HardwareKind.Gpu, SensorKind.Load),
            new("/sim/gpu/power", "GPU Package", "NVIDIA GeForce GTX 970", HardwareKind.Gpu, SensorKind.Power),
            new("/sim/lpc/t1", "System", "Nuvoton NCT6798D", HardwareKind.SuperIo, SensorKind.Temperature),
            new("/sim/lpc/t2", "VRM MOS", "Nuvoton NCT6798D", HardwareKind.SuperIo, SensorKind.Temperature),
            new("/sim/lpc/t3", "Chipset", "Nuvoton NCT6798D", HardwareKind.SuperIo, SensorKind.Temperature),
            new("/sim/ram/t", "DIMM #1", "Memoria", HardwareKind.Memory, SensorKind.Temperature),
            new("/sim/nvme/t", "Temperatura", "NVMe 1 TB", HardwareKind.Storage, SensorKind.Temperature),
            new("/sim/ssd/t", "Temperatura", "SSD SATA 120 GB", HardwareKind.Storage, SensorKind.Temperature),
            new("/sim/hdd/t", "Temperatura", "HDD 1 TB", HardwareKind.Storage, SensorKind.Temperature),
        };
        void Add(string id, string name, HardwareKind hw, double max)
        {
            var hwName = hw == HardwareKind.Gpu ? "NVIDIA GeForce GTX 970" : "Nuvoton NCT6798D";
            _ch.Add(new Ch { Id = id + "/control", Name = name, Hw = hw, Rpm = id + "/rpm", MaxRpm = max });
            s.Add(new(id + "/rpm", name, hwName, hw, SensorKind.Fan));
            s.Add(new(id + "/control", name, hwName, hw, SensorKind.Control));
        }
        Add("/sim/lpc/fan2", "CPU Fan", HardwareKind.SuperIo, 2800);          // H55 pump
        Add("/sim/lpc/fan7", "CPU Optional Fan", HardwareKind.SuperIo, 1700); // H55 radiator fan
        Add("/sim/lpc/fan1", "Chassis Fan #1", HardwareKind.SuperIo, 1400);
        Add("/sim/lpc/fan3", "Chassis Fan #2", HardwareKind.SuperIo, 1400);
        Add("/sim/lpc/fan4", "Chassis Fan #3", HardwareKind.SuperIo, 1500);
        Add("/sim/gpu/fan", "GPU Fan", HardwareKind.Gpu, 3200);
        _ch.First(c => c.Name == "CPU Fan").AutoDuty = 100;
        foreach (var x in s) _v[x.Id] = null;
        Set("/sim/cpu/tctl", 46); Set("/sim/cpu/ccd1", 44); Set("/sim/gpu/core", 41); Set("/sim/lpc/t1", 34);
        Set("/sim/lpc/t2", 44); Set("/sim/lpc/t3", 48); Set("/sim/ram/t", 38); Set("/sim/nvme/t", 41); Set("/sim/ssd/t", 33); Set("/sim/hdd/t", 34);
        Update(new[] { UpdateClass.Fast, UpdateClass.Medium, UpdateClass.Slow });
        return new MachineInfo
        {
            Backend = Name, Simulated = true, Sensors = s,
            Channels = _ch.Select(c => new FanChannelInfo(c.Id, c.Name, c.Hw == HardwareKind.Gpu ? "NVIDIA GeForce GTX 970" : "Nuvoton NCT6798D", c.Hw, c.Rpm)).ToList(),
            Notes = { "Datos simulados: no se está leyendo hardware real." },
            Detected =
            {
                new DetectedPart { Kind = "cpu", Model = "AMD Ryzen 5 3600 6-Core Processor", Fields = { ["nucleos"] = "6 / 12", ["frecuencia"] = "3,6 GHz (base)", ["socket"] = "AM4" } },
                new DetectedPart { Kind = "motherboard", Model = "ASUS TUF GAMING B550-PLUS", Fields = { ["fabricante"] = "ASUSTeK COMPUTER INC.", ["super_io"] = "Nuvoton NCT6798D", ["cabezales_fan"] = "5 controlables" } },
                new DetectedPart { Kind = "gpu", Model = "NVIDIA GeForce GTX 970", Fields = { ["memoria"] = "4 GB", ["ventiladores"] = "1 canal de control" } },
                new DetectedPart { Kind = "memory", Model = "Kingston KHX3200C16D4/8GX", Fields = { ["capacidad"] = "16 GB (2 × 8 GB)", ["tipo"] = "DDR4", ["velocidad"] = "3200 MT/s", ["modulos"] = "2" } },
                new DetectedPart { Kind = "storage", Model = "Samsung SSD 970 EVO Plus 500GB", Fields = { ["capacidad"] = "500 GB", ["tipo"] = "SSD NVMe", ["interfaz"] = "NVMe" } },
            }
        };
    }

    void Set(string id, double v) => _v[id] = (float)Math.Round(v, 1);
    double Get(string id) => _v.TryGetValue(id, out var v) && v is not null ? v.Value : 0;
    double Duty(string name) { var c = _ch.First(x => x.Name == name); return (c.Software ? c.Duty : c.AutoDuty) / 100; }

    public void Update(IReadOnlyCollection<UpdateClass> due)
    {
        lock (_lock)
        {
            var now = DateTime.UtcNow;
            var dt = Math.Clamp((now - _last).TotalSeconds, 0.05, 5);
            _last = now; _t += dt;

            if (ForcedLoad is { } fl) { _cpuLoad += (fl - _cpuLoad) * 0.5; _gpuLoad += (fl * 0.9 - _gpuLoad) * 0.5; }
            else
            {
                _cpuLoad = Math.Clamp(_cpuLoad + (_rnd.NextDouble() - .5) * .15 + (.3 - _cpuLoad) * .05, .03, 1);
                _gpuLoad = Math.Clamp(_gpuLoad + (_rnd.NextDouble() - .5) * .12 + (.2 - _gpuLoad) * .05, .0, 1);
            }

            double caseAir = Duty("Chassis Fan #1") + Duty("Chassis Fan #2") + Duty("Chassis Fan #3");
            double ambient = 24, inside = ambient + 4 + 10 * (_cpuLoad + _gpuLoad) / (1 + caseAir);
            double pump = Duty("CPU Fan"), rad = Duty("CPU Optional Fan");
            double cpuTarget = inside + 8 + 52 * _cpuLoad / (0.55 + 0.9 * rad * Math.Max(pump, .2));
            double gpuFan = Duty("GPU Fan");
            double gpuTarget = inside + 6 + 48 * _gpuLoad / (0.5 + 1.1 * gpuFan);
            double k = 1 - Math.Exp(-dt / 6);
            Set("/sim/cpu/tctl", Get("/sim/cpu/tctl") + (cpuTarget - Get("/sim/cpu/tctl")) * k + (_rnd.NextDouble() - .5) * .6);
            Set("/sim/cpu/ccd1", Get("/sim/cpu/tctl") - 2.5);
            Set("/sim/cpu/load", _cpuLoad * 100);
            Set("/sim/cpu/power", 18 + 70 * _cpuLoad);
            Set("/sim/gpu/core", Get("/sim/gpu/core") + (gpuTarget - Get("/sim/gpu/core")) * k * .7);
            Set("/sim/gpu/load", _gpuLoad * 100);
            Set("/sim/gpu/power", 15 + 130 * _gpuLoad);
            Set("/sim/lpc/t1", Get("/sim/lpc/t1") + (inside - Get("/sim/lpc/t1")) * k * .5);
            Set("/sim/lpc/t2", Get("/sim/lpc/t2") + (inside + 10 + 20 * _cpuLoad - Get("/sim/lpc/t2")) * k * .5);
            Set("/sim/lpc/t3", Get("/sim/lpc/t3") + (inside + 14 - Get("/sim/lpc/t3")) * k * .3);
            if (due.Contains(UpdateClass.Medium)) Set("/sim/ram/t", inside + 8 + 6 * _cpuLoad);
            if (due.Contains(UpdateClass.Slow))
            {
                Set("/sim/nvme/t", inside + 12 + 4 * _cpuLoad);
                Set("/sim/ssd/t", inside + 3);
                Set("/sim/hdd/t", inside + 5);
            }
            foreach (var c in _ch)
            {
                var d = (c.Software ? c.Duty : c.AutoDuty) / 100;
                double rpm = d < 0.08 ? 0 : c.MaxRpm * (0.18 + 0.82 * d) + (_rnd.NextDouble() - .5) * 20;
                if (BreakFan && c.Name == "Chassis Fan #3") rpm = 0;
                Set(c.Rpm, rpm);
                Set(c.Id, d * 100);
            }
        }
    }

    public float? Read(string sensorId) { lock (_lock) return _v.TryGetValue(sensorId, out var v) ? v : null; }

    public bool SetDuty(string channelId, double duty)
    {
        lock (_lock)
        {
            var c = _ch.FirstOrDefault(x => x.Id == channelId);
            if (c is null) return false;
            c.Software = true; c.Duty = Math.Clamp(duty, 0, 100);
            return true;
        }
    }

    public void Restore(string channelId) { lock (_lock) { var c = _ch.FirstOrDefault(x => x.Id == channelId); if (c is not null) c.Software = false; } }
    public void RestoreAll() { lock (_lock) foreach (var c in _ch) c.Software = false; }
    public bool IsSoftware(string channelId) { lock (_lock) return _ch.First(c => c.Id == channelId).Software; }
    public void Dispose() => RestoreAll();
}
