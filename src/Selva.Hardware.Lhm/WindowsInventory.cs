using System.Globalization;
using System.Management;
using LibreHardwareMonitor.Hardware;
using Selva.Core;

namespace Selva.Hardware.Lhm;

/// <summary>
/// What the PC says about itself: WMI (SMBIOS tables, display and storage drivers) plus the names
/// LibreHardwareMonitor reads from the chips. Each query is independent: one failing does not
/// lose the rest. Cases, AIO coolers and fans have no data connection, so they never appear here.
/// </summary>
static class WindowsInventory
{
    public sealed record SensorSnap(SensorType SensorType, string Name, float? Value);
    public sealed record HwSnap(HardwareType HardwareType, string Name, List<SensorSnap> Sensors);

    /// <summary>Copies what the inventory needs from LibreHardwareMonitor; call under the backend lock (fast).</summary>
    public static List<HwSnap> Snapshot(IComputer pc) =>
        All(pc.Hardware).Select(h => new HwSnap(h.HardwareType, h.Name, h.Sensors.Select(x => new SensorSnap(x.SensorType, x.Name, x.Value)).ToList())).ToList();

    /// <summary>Slow (WMI); runs without the backend lock so fan control never waits for it.</summary>
    public static List<DetectedPart> Read(List<HwSnap> hw, int boardFanHeaders)
    {
        var parts = new List<DetectedPart>();
        Try(() => Cpu(parts, hw));
        Try(() => Board(parts, hw, boardFanHeaders));
        Try(() => Gpus(parts, hw));
        Try(() => Memory(parts));
        Try(() => Disks(parts, hw));
        return parts;
    }

    static void Cpu(List<DetectedPart> parts, List<HwSnap> hw)
    {
        foreach (var o in Query("SELECT Name, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed, SocketDesignation FROM Win32_Processor"))
        {
            var p = new DetectedPart { Kind = "cpu", Model = Clean(Str(o, "Name")) ?? hw.FirstOrDefault(h => h.HardwareType == HardwareType.Cpu)?.Name ?? "" };
            if (Num(o, "NumberOfCores") is { } c) p.Fields["nucleos"] = Num(o, "NumberOfLogicalProcessors") is { } t ? $"{c} / {t}" : $"{c}";
            if (Num(o, "MaxClockSpeed") is { } mhz && mhz > 0) p.Fields["frecuencia"] = $"{mhz / 1000.0:0.0#} GHz (base)".Replace('.', ',');
            if (Str(o, "SocketDesignation") is { } sock && !sock.Contains("socket 0", StringComparison.OrdinalIgnoreCase)) p.Fields["socket"] = sock;
            parts.Add(p);
            return; // one CPU package
        }
    }

    static void Board(List<DetectedPart> parts, List<HwSnap> hw, int fanHeaders)
    {
        var p = new DetectedPart { Kind = "motherboard" };
        foreach (var o in Query("SELECT Manufacturer, Product FROM Win32_BaseBoard"))
        {
            var maker = Clean(Str(o, "Manufacturer"));
            var product = Clean(Str(o, "Product"));
            if (maker is not null) p.Fields["fabricante"] = maker;
            p.Model = product is null ? "" : maker is not null && !product.Contains(Brand(maker), StringComparison.OrdinalIgnoreCase) ? $"{Brand(maker)} {product}" : product;
            break;
        }
        if (string.IsNullOrEmpty(p.Model)) p.Model = hw.FirstOrDefault(h => h.HardwareType == HardwareType.Motherboard)?.Name ?? "";
        foreach (var o in Query("SELECT SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS"))
        {
            var v = Clean(Str(o, "SMBIOSBIOSVersion"));
            var date = Str(o, "ReleaseDate") is { Length: >= 8 } d ? $" ({d[6..8]}-{d[4..6]}-{d[..4]})" : "";
            if (v is not null) p.Fields["bios"] = v + date;
            break;
        }
        if (hw.FirstOrDefault(h => h.HardwareType == HardwareType.SuperIO) is { } sio) p.Fields["super_io"] = sio.Name;
        if (fanHeaders > 0) p.Fields["cabezales_fan"] = $"{fanHeaders} controlables";
        if (p.Model.Length > 0) parts.Add(p);
    }

    static void Gpus(List<DetectedPart> parts, List<HwSnap> hw)
    {
        var gpus = hw.Where(h => h.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel).ToList();
        var wmi = Query("SELECT Name, AdapterRAM, DriverVersion, PNPDeviceID FROM Win32_VideoController")
            .Where(o => Str(o, "PNPDeviceID")?.StartsWith("PCI", StringComparison.OrdinalIgnoreCase) == true)
            .ToList();
        // Sensor-capable GPUs first (their names are exact); integrated adapters only through WMI.
        foreach (var g in gpus)
        {
            var p = new DetectedPart { Kind = "gpu", Model = g.Name };
            var w = wmi.FirstOrDefault(o => Same(Str(o, "Name"), g.Name));
            if (w is not null) wmi.Remove(w);
            var total = g.Sensors.FirstOrDefault(s => s.SensorType == SensorType.SmallData && s.Name.Contains("Memory Total", StringComparison.OrdinalIgnoreCase))?.Value;
            if (total is > 0) p.Fields["memoria"] = Gb(total.Value * 1024d * 1024d);
            else if (w is not null && Num(w, "AdapterRAM") is > 0 and var ram) p.Fields["memoria"] = Gb(ram);
            if (w is not null && Str(w, "DriverVersion") is { } drv) p.Fields["driver"] = NvidiaDriver(g.Name, drv);
            var fans = g.Sensors.Count(s => s.SensorType == SensorType.Control);
            if (fans > 0) p.Fields["ventiladores"] = fans == 1 ? "1 canal de control" : $"{fans} canales de control";
            parts.Add(p);
        }
        foreach (var w in wmi)
        {
            var name = Clean(Str(w, "Name"));
            if (name is null || name.Contains("Basic", StringComparison.OrdinalIgnoreCase)) continue;
            var p = new DetectedPart { Kind = "gpu", Model = name };
            if (Str(w, "DriverVersion") is { } drv) p.Fields["driver"] = drv;
            parts.Add(p);
        }
    }

    /// <summary>One component per kind of module, so a kit of 2 × 8 GB and a loose 16 GB stick both show up.</summary>
    static void Memory(List<DetectedPart> parts)
    {
        var mods = Query("SELECT Capacity, Speed, ConfiguredClockSpeed, Manufacturer, PartNumber, SMBIOSMemoryType, DeviceLocator FROM Win32_PhysicalMemory").ToList();
        if (mods.Count == 0) return;
        var groups = mods.GroupBy(o => (Maker: Maker(Clean(Str(o, "Manufacturer"))), Part: Clean(Str(o, "PartNumber")), Size: Num(o, "Capacity") ?? 0)).ToList();
        foreach (var g in groups)
        {
            var list = g.ToList();
            double size = g.Key.Size;
            var name = string.Join(" ", new[] { g.Key.Maker, g.Key.Part }.Where(x => x is not null));
            var p = new DetectedPart { Kind = "memory", Model = name.Length > 0 ? name : $"Módulo de {Gb(size)}" };
            p.Fields["capacidad"] = list.Count > 1 ? $"{Gb(size * list.Count)} ({list.Count} × {Gb(size)})" : Gb(size);
            p.Fields["modulos"] = string.Join(", ", list.Select(o => Clean(Str(o, "DeviceLocator"))).Where(x => x is not null)) is { Length: > 0 } slots
                ? $"{list.Count} · {slots}" : list.Count.ToString(CultureInfo.InvariantCulture);
            var type = Num(list[0], "SMBIOSMemoryType") switch { 20 => "DDR", 21 => "DDR2", 24 => "DDR3", 26 => "DDR4", 34 => "DDR5", _ => null };
            if (type is not null) p.Fields["tipo"] = type;
            var rated = list.Select(o => Num(o, "Speed")).Max();
            var conf = list.Select(o => Num(o, "ConfiguredClockSpeed")).Max();
            if (rated is > 0) p.Fields["velocidad"] = conf is > 0 && conf != rated ? $"{rated} MT/s (funcionando a {conf})" : $"{rated} MT/s";
            parts.Add(p);
        }
    }

    /// <summary>SMBIOS often stores the maker as a JEDEC code ("04CD") or "Unknown"; drop those.</summary>
    static string? Maker(string? m) =>
        m is null || m.Contains("Unknown", StringComparison.OrdinalIgnoreCase) || System.Text.RegularExpressions.Regex.IsMatch(m, "^[0-9A-Fa-f]{4,}$") ? null : m;

    static void Disks(List<DetectedPart> parts, List<HwSnap> hw)
    {
        var found = Query("SELECT DeviceId, FriendlyName, MediaType, BusType, Size FROM MSFT_PhysicalDisk", @"root\Microsoft\Windows\Storage").ToList();
        // Drive letters per disk number, so each disk can be matched with what Explorer shows.
        var letters = Query("SELECT DiskNumber, DriveLetter FROM MSFT_Partition", @"root\Microsoft\Windows\Storage")
            .Select(o => (Disk: Num(o, "DiskNumber"), Letter: o["DriveLetter"] is char c && c != '\0' ? c.ToString() : Str(o, "DriveLetter")))
            .Where(x => x.Disk is not null && !string.IsNullOrWhiteSpace(x.Letter) && x.Letter != "\0")
            .GroupBy(x => x.Disk!.Value).ToDictionary(g => g.Key, g => string.Join(", ", g.Select(x => x.Letter + ":").OrderBy(x => x)));
        foreach (var o in found)
        {
            var bus = Num(o, "BusType");
            if (bus is 7 or 12 or 13 or 14 or 15) continue; // USB, SD/MMC, virtual, file-backed, Storage Spaces
            var name = Clean(Str(o, "FriendlyName"));
            if (name is null) continue;
            var p = new DetectedPart { Kind = "storage", Model = name };
            if (Num(o, "Size") is > 0 and var size) p.Fields["capacidad"] = Gb(size, disk: true);
            var media = Num(o, "MediaType") switch { 3 => "HDD", 4 => "SSD", _ => null };
            var iface = bus switch { 17 => "NVMe", 11 => "SATA", 8 => "RAID", 10 => "SAS", _ => null };
            if (media is not null || iface == "NVMe") p.Fields["tipo"] = iface == "NVMe" ? "SSD NVMe" : media!;
            if (iface is not null) p.Fields["interfaz"] = iface;
            if (ulong.TryParse(Str(o, "DeviceId"), out var num) && letters.TryGetValue(num, out var l)) p.Fields["unidades"] = l;
            parts.Add(p);
        }
        if (found.Count == 0)
            foreach (var d in hw.Where(h => h.HardwareType == HardwareType.Storage))
                parts.Add(new DetectedPart { Kind = "storage", Model = d.Name });
    }

    // ---- helpers ----

    static IEnumerable<IHardware> All(IEnumerable<IHardware> hws)
    {
        foreach (var h in hws)
        {
            yield return h;
            foreach (var s in All(h.SubHardware)) yield return s;
        }
    }

    static List<ManagementBaseObject> Query(string wql, string scope = @"root\CIMV2")
    {
        try
        {
            using var s = new ManagementObjectSearcher(scope, wql);
            return s.Get().Cast<ManagementBaseObject>().ToList();
        }
        catch { return new(); }
    }

    static void Try(Action a) { try { a(); } catch { } }

    static string? Str(ManagementBaseObject o, string p)
    {
        try { return o[p]?.ToString()?.Trim(); } catch { return null; }
    }

    static ulong? Num(ManagementBaseObject o, string p)
    {
        try { return o[p] is { } v ? Convert.ToUInt64(v, CultureInfo.InvariantCulture) : null; } catch { return null; }
    }

    /// <summary>Drops SMBIOS filler ("To be filled by O.E.M.", "Default string") and repeated spaces.</summary>
    static string? Clean(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = string.Join(' ', s.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        string[] filler = { "to be filled", "default string", "system product name", "not specified", "none", "undefined" };
        return filler.Any(f => s.Contains(f, StringComparison.OrdinalIgnoreCase)) ? null : s;
    }

    static string Brand(string maker) => maker.Split(' ', ',')[0] switch
    {
        var m when m.StartsWith("ASUSTeK", StringComparison.OrdinalIgnoreCase) => "ASUS",
        var m when m.StartsWith("Micro-Star", StringComparison.OrdinalIgnoreCase) => "MSI",
        var m when m.StartsWith("Gigabyte", StringComparison.OrdinalIgnoreCase) => "Gigabyte",
        var m when m.StartsWith("ASRock", StringComparison.OrdinalIgnoreCase) => "ASRock",
        var m => m,
    };

    static bool Same(string? a, string b) => a is not null && (a.Contains(b, StringComparison.OrdinalIgnoreCase) || b.Contains(a, StringComparison.OrdinalIgnoreCase));

    static string Gb(double bytes, bool disk = false)
    {
        // Disks are sold in decimal gigabytes, RAM and VRAM in binary ones.
        double gb = disk ? bytes / 1e9 : bytes / (1024d * 1024 * 1024);
        if (disk && gb >= 1000) return $"{gb / 1000:0.#} TB".Replace('.', ',');
        return (gb >= 10 || Math.Abs(gb - Math.Round(gb)) < 0.05 ? $"{Math.Round(gb):0} GB" : $"{gb:0.#} GB").Replace('.', ',');
    }

    /// <summary>Windows reports NVIDIA drivers as 31.0.15.3699; NVIDIA calls that 536.99.</summary>
    static string NvidiaDriver(string gpu, string wmi)
    {
        if (!gpu.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase)) return wmi;
        var digits = wmi.Replace(".", "");
        return digits.Length >= 5 ? $"{digits[^5..^2]}.{digits[^2..]} ({wmi})" : wmi;
    }
}
