using System.IO.Pipes;
using System.Runtime.CompilerServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Selva.Core.Config;
using Selva.Core.Engine;
using Selva.Core.Hardware;
using Selva.Core.Ipc;

namespace Selva.Service;

public static class Program
{
    public static void Main(string[] args)
    {
        var builder = Host.CreateApplicationBuilder(args);
        builder.Services.AddWindowsService(o => o.ServiceName = "SelvaTermica");
        builder.Services.AddSingleton(new ServiceOptions(
            Simulate: args.Contains("--simulate") || !OperatingSystem.IsWindows(),
            ConfigPath: ArgValue(args, "--config") ?? ConfigStore.ServicePath,
            PipeName: ArgValue(args, "--pipe")));
        builder.Services.AddHostedService<SelvaWorker>();
        builder.Build().Run();
    }

    static string? ArgValue(string[] args, string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}

public sealed record ServiceOptions(bool Simulate, string ConfigPath, string? PipeName);

public sealed class SelvaWorker(ServiceOptions opt, ILogger<SelvaWorker> log, IHostApplicationLifetime life) : IHostedService
{
    SelvaEngine? _engine;
    PipeServer? _server;

    public Task StartAsync(CancellationToken ct)
    {
        var cfg = ConfigStore.Load(opt.ConfigPath);
        IHardwareBackend backend = opt.Simulate ? new SimulatedBackend() : CreateLhm();
        _engine = new SelvaEngine(backend, cfg)
        {
            Persist = c =>
            {
                try { ConfigStore.Save(opt.ConfigPath, c); }
                catch (Exception ex) { log.LogWarning(ex, "No se pudo guardar la configuración"); }
            }
        };
        // The inventory (WMI) is read in the background after start: save it when it arrives.
        _engine.MachineChanged += SaveInventory;
        _engine.Start();
        foreach (var n in _engine.Machine.Notes) log.LogWarning("{Note}", n);
        SaveInventory(_engine.Machine);
        log.LogInformation("Selva Térmica: {Backend}, {Sensors} sensores, {Channels} canales de ventilador",
            backend.Name, _engine.Machine.Sensors.Count, _engine.Machine.Channels.Count);

        _server = new PipeServer(_engine, opt.PipeName, OperatingSystem.IsWindows() ? CreateSecuredPipe : null);
        _server.Start();
        return Task.CompletedTask;
    }

    /// <summary>
    /// Local record of what this PC reported about itself, next to the program:
    /// C:\Program Files\SelvaTermica\datos\equipo.json (only the service can write there).
    /// </summary>
    void SaveInventory(Selva.Core.MachineInfo m)
    {
        if (m.Detected.Count == 0) return;
        try
        {
            var dir = Path.Combine(InstallRoot(), "datos");
            Directory.CreateDirectory(dir);
            var data = new { detectado = DateTimeOffset.Now, lector = m.Backend, componentes = m.Detected, cabezales = m.Channels.Select(c => new { c.Name, c.Hardware }) };
            var tmp = Path.Combine(dir, "equipo.json.tmp");
            File.WriteAllText(tmp, System.Text.Json.JsonSerializer.Serialize(data, Selva.Core.Json.Pretty));
            File.Move(tmp, Path.Combine(dir, "equipo.json"), overwrite: true);
        }
        catch (Exception ex) { log.LogWarning(ex, "No se pudo guardar el inventario del equipo"); }
    }

    /// <summary>The service lives in &lt;install&gt;\service; the data folder goes beside it.</summary>
    static string InstallRoot()
    {
        var dir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return Path.GetFileName(dir).Equals("service", StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(dir)! : dir;
    }

    /// <summary>Kept out of line so the LibreHardwareMonitor assembly is only loaded when used.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    static IHardwareBackend CreateLhm() => new Selva.Hardware.Lhm.LhmBackend();

    /// <summary>
    /// The service runs as LocalSystem; signed-in users may read snapshots and send commands.
    /// Commands are clamped by <see cref="SelvaConfig.Sanitize"/> and cannot turn off the safety limits.
    /// </summary>
    static NamedPipeServerStream CreateSecuredPipe(string name)
    {
        var sec = new PipeSecurity();
        sec.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), PipeAccessRights.FullControl, AccessControlType.Allow));
        sec.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), PipeAccessRights.FullControl, AccessControlType.Allow));
        sec.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.InteractiveSid, null), PipeAccessRights.ReadWrite, AccessControlType.Allow));
        return NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, sec);
    }

    public Task StopAsync(CancellationToken ct)
    {
        _server?.Dispose();
        _engine?.Dispose(); // hands every fan back to the BIOS
        log.LogInformation("Selva Térmica detenido; ventiladores devueltos a la BIOS.");
        return Task.CompletedTask;
    }
}
