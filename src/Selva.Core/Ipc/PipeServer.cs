using System.IO.Pipes;
using System.Text;
using System.Threading.Channels;
using Selva.Core.Config;
using Selva.Core.Engine;

namespace Selva.Core.Ipc;

/// <summary>
/// Serves the engine to any number of local clients. A snapshot is serialized once and only
/// when at least one client is connected; slow clients drop old snapshots instead of stalling the loop.
/// </summary>
public sealed class PipeServer : IDisposable
{
    readonly SelvaEngine _engine;
    readonly Func<NamedPipeServerStream> _factory;
    readonly CancellationTokenSource _cts = new();
    readonly List<Channel<string>> _clients = new();
    Task? _accept;

    public int ClientCount { get { lock (_clients) return _clients.Count; } }
    public string PipeName { get; }

    public PipeServer(SelvaEngine engine, string? pipeName = null, Func<string, NamedPipeServerStream>? factory = null)
    {
        _engine = engine;
        PipeName = pipeName ?? Protocol.PipeName;
        var f = factory ?? (name => new NamedPipeServerStream(name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous));
        _factory = () => f(PipeName);
        _engine.SnapshotReady += s => Broadcast("snapshot", s);
        _engine.ConfigChanged += c => Broadcast("config", c);
        _engine.MachineChanged += m => Broadcast("machine", m);
    }

    public void Start() => _accept = Task.Run(AcceptLoop);

    async Task AcceptLoop()
    {
        while (!_cts.IsCancellationRequested)
        {
            NamedPipeServerStream? pipe = null;
            try
            {
                pipe = _factory();
                await pipe.WaitForConnectionAsync(_cts.Token);
                _ = Task.Run(() => Serve(pipe));
            }
            catch (OperationCanceledException) { pipe?.Dispose(); break; }
            catch (Exception) { pipe?.Dispose(); await Task.Delay(500); }
        }
    }

    void Broadcast<T>(string type, T payload)
    {
        Channel<string>[] targets;
        lock (_clients) { if (_clients.Count == 0) return; targets = _clients.ToArray(); }
        var line = Protocol.Encode(type, payload);
        foreach (var c in targets) c.Writer.TryWrite(line);
    }

    async Task Serve(NamedPipeServerStream pipe)
    {
        var outbox = Channel.CreateBounded<string>(new BoundedChannelOptions(8) { FullMode = BoundedChannelFullMode.DropOldest });
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
        using (pipe)
        {
            var writer = new StreamWriter(pipe, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
            var reader = new StreamReader(pipe, Encoding.UTF8);
            var hello = new Protocol.Hello { Machine = _engine.Machine, Config = _engine.Config, SafeMode = _engine.SafeMode };
            outbox.Writer.TryWrite(Protocol.Encode("hello", hello));
            if (_engine.Last is { } last) outbox.Writer.TryWrite(Protocol.Encode("snapshot", last));
            lock (_clients) _clients.Add(outbox);

            var send = Task.Run(async () =>
            {
                try { await foreach (var line in outbox.Reader.ReadAllAsync(cts.Token)) await writer.WriteLineAsync(line); }
                catch { }
                cts.Cancel();
            });
            try
            {
                while (!cts.IsCancellationRequested)
                {
                    var line = await reader.ReadLineAsync(cts.Token);
                    if (line is null) break;
                    if (line.Length > 1_000_000) break; // a config is a few KB; refuse anything absurd
                    var env = Protocol.Decode(line);
                    if (env is null) continue;
                    try { Handle(env, outbox); }
                    catch (Exception ex) { outbox.Writer.TryWrite(Protocol.Encode("error", new Protocol.ErrorMessage { Message = ex.Message })); }
                }
            }
            catch (Exception) { }
            finally
            {
                lock (_clients) _clients.Remove(outbox);
                outbox.Writer.TryComplete();
                cts.Cancel();
                try { await send; } catch { }
            }
        }
    }

    void Handle(Protocol.Envelope env, Channel<string> outbox)
    {
        switch (env.T)
        {
            case "setConfig":
                if (Protocol.Payload<SelvaConfig>(env) is { } cfg) _engine.UpdateConfig(cfg);
                break;
            case "safe":
                _engine.SetSafeMode(Protocol.Payload<Protocol.SafeRequest>(env)?.On ?? false);
                break;
            case "identify":
                if (Protocol.Payload<Protocol.IdentifyRequest>(env) is { } id && _engine.Machine.Channels.Any(c => c.Id == id.Channel))
                    _engine.Identify(id.Channel, id.Seconds);
                break;
            case "getConfig":
                outbox.Writer.TryWrite(Protocol.Encode("config", _engine.Config));
                break;
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        try { _accept?.Wait(1000); } catch { }
    }
}
