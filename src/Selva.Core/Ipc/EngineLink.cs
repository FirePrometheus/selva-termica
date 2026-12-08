using System.IO.Pipes;
using System.Text;
using Selva.Core.Config;
using Selva.Core.Engine;
using Selva.Core.Hardware;

namespace Selva.Core.Ipc;

/// <summary>How the app talks to an engine: the Windows service over a pipe, or one it runs itself.</summary>
public interface IEngineLink : IAsyncDisposable
{
    bool IsLocal { get; }
    string Description { get; }
    MachineInfo Machine { get; }
    SelvaConfig Config { get; }
    bool SafeMode { get; }
    event Action<Snapshot>? Snapshot;
    event Action<SelvaConfig>? ConfigChanged;
    /// <summary>The machine description changed (the inventory arrives a few seconds after start).</summary>
    event Action<MachineInfo>? MachineChanged;
    event Action? Disconnected;
    Task SetConfigAsync(SelvaConfig cfg);
    Task SetSafeAsync(bool on);
    Task IdentifyAsync(string channelId, int seconds = 6);
}

/// <summary>Runs an engine inside the app (demo mode, or when the service is not installed).</summary>
public sealed class LocalEngineLink : IEngineLink
{
    readonly SelvaEngine _engine;
    public SimulatedBackend? Simulation { get; }

    public LocalEngineLink(IHardwareBackend backend, SelvaConfig cfg, string? persistPath)
    {
        Simulation = backend as SimulatedBackend;
        _engine = new SelvaEngine(backend, cfg);
        if (persistPath is not null) _engine.Persist = c => { try { ConfigStore.Save(persistPath, c); } catch { } };
        _engine.SnapshotReady += s => Snapshot?.Invoke(s);
        _engine.ConfigChanged += c => ConfigChanged?.Invoke(c);
        _engine.MachineChanged += m => MachineChanged?.Invoke(m);
        _engine.Start();
    }

    public bool IsLocal => true;
    public string Description => Simulation is not null ? "Simulación local (sin servicio)" : "Motor local";
    public MachineInfo Machine => _engine.Machine;
    public SelvaConfig Config => _engine.Config;
    public bool SafeMode => _engine.SafeMode;
    public event Action<Snapshot>? Snapshot;
    public event Action<SelvaConfig>? ConfigChanged;
    public event Action<MachineInfo>? MachineChanged;
    public event Action? Disconnected { add { } remove { } }
    public Task SetConfigAsync(SelvaConfig cfg) { _engine.UpdateConfig(cfg); return Task.CompletedTask; }
    public Task SetSafeAsync(bool on) { _engine.SetSafeMode(on); return Task.CompletedTask; }
    public Task IdentifyAsync(string channelId, int seconds = 6) { _engine.Identify(channelId, seconds); return Task.CompletedTask; }
    public ValueTask DisposeAsync() { _engine.Dispose(); return ValueTask.CompletedTask; }
}

/// <summary>Connects to the Windows service.</summary>
public sealed class PipeEngineLink : IEngineLink
{
    readonly NamedPipeClientStream _pipe;
    readonly StreamWriter _writer;
    readonly StreamReader _reader;
    readonly CancellationTokenSource _cts = new();
    readonly SemaphoreSlim _sendLock = new(1, 1);
    Protocol.Hello _hello = new();

    PipeEngineLink(NamedPipeClientStream pipe)
    {
        _pipe = pipe;
        _writer = new StreamWriter(pipe, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
        _reader = new StreamReader(pipe, Encoding.UTF8);
    }

    /// <summary>Returns null if no service answers within the timeout.</summary>
    public static async Task<PipeEngineLink?> TryConnectAsync(int timeoutMs = 1500, string? pipeName = null)
    {
        var pipe = new NamedPipeClientStream(".", pipeName ?? Protocol.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        try
        {
            using var cts = new CancellationTokenSource(timeoutMs);
            await pipe.ConnectAsync(cts.Token);
            var link = new PipeEngineLink(pipe);
            var first = await link._reader.ReadLineAsync(cts.Token);
            var env = first is null ? null : Protocol.Decode(first);
            if (env?.T != "hello" || Protocol.Payload<Protocol.Hello>(env) is not { } hello) { await link.DisposeAsync(); return null; }
            link._hello = hello;
            link.SafeMode = hello.SafeMode;
            _ = Task.Run(link.ReadLoop);
            return link;
        }
        catch { await pipe.DisposeAsync(); return null; }
    }

    async Task ReadLoop()
    {
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                var line = await _reader.ReadLineAsync(_cts.Token);
                if (line is null) break;
                var env = Protocol.Decode(line);
                if (env is null) continue;
                switch (env.T)
                {
                    case "snapshot":
                        if (Protocol.Payload<Snapshot>(env) is { } s) { SafeMode = s.SafeMode; Snapshot?.Invoke(s); }
                        break;
                    case "config":
                        if (Protocol.Payload<SelvaConfig>(env) is { } c) { _hello.Config = c; ConfigChanged?.Invoke(c); }
                        break;
                    case "machine":
                        if (Protocol.Payload<MachineInfo>(env) is { } m) { _hello.Machine = m; MachineChanged?.Invoke(m); }
                        break;
                }
            }
        }
        catch { }
        Disconnected?.Invoke();
    }

    async Task Send<T>(string type, T payload)
    {
        await _sendLock.WaitAsync();
        try { await _writer.WriteLineAsync(Protocol.Encode(type, payload)); }
        finally { _sendLock.Release(); }
    }

    public bool IsLocal => false;
    public string Description => "Servicio Selva Térmica";
    public MachineInfo Machine => _hello.Machine;
    public SelvaConfig Config => _hello.Config.Clone();
    public bool SafeMode { get; private set; }
    public event Action<Snapshot>? Snapshot;
    public event Action<SelvaConfig>? ConfigChanged;
    public event Action<MachineInfo>? MachineChanged;
    public event Action? Disconnected;
    public Task SetConfigAsync(SelvaConfig cfg) => Send("setConfig", cfg);
    public Task SetSafeAsync(bool on) { SafeMode = on; return Send("safe", new Protocol.SafeRequest { On = on }); }
    public Task IdentifyAsync(string channelId, int seconds = 6) => Send("identify", new Protocol.IdentifyRequest { Channel = channelId, Seconds = seconds });

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        await _pipe.DisposeAsync();
    }
}
