using System.Text.Json;
using Selva.Core.Config;

namespace Selva.Core.Ipc;

/// <summary>
/// Newline-delimited JSON over a named pipe. One message per line: {"t": type, "d": payload}.
/// Server → client: hello, snapshot, config, error. Client → server: setConfig, safe, identify.
/// </summary>
public static class Protocol
{
    public const string PipeName = "SelvaTermica";
    public const int Version = 1;

    public sealed class Envelope
    {
        public string T { get; set; } = "";
        public JsonElement? D { get; set; }
    }

    public sealed class Hello
    {
        public int Version { get; set; } = Protocol.Version;
        public MachineInfo Machine { get; set; } = new();
        public SelvaConfig Config { get; set; } = new();
        public bool SafeMode { get; set; }
    }

    public sealed class SafeRequest { public bool On { get; set; } }
    public sealed class IdentifyRequest { public string Channel { get; set; } = ""; public int Seconds { get; set; } = 6; }
    public sealed class ErrorMessage { public string Message { get; set; } = ""; }

    public static string Encode<T>(string type, T payload) =>
        JsonSerializer.Serialize(new { t = type, d = payload }, Json.Options);

    public static Envelope? Decode(string line)
    {
        try { return JsonSerializer.Deserialize<Envelope>(line, Json.Options); }
        catch (JsonException) { return null; }
    }

    public static T? Payload<T>(Envelope e) => e.D is { } d ? d.Deserialize<T>(Json.Options) : default;
}
