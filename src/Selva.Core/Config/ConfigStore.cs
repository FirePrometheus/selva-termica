using System.Text.Json;

namespace Selva.Core.Config;

public static class ConfigStore
{
    /// <summary>Config owned by the Windows service (readable by the app, written only by the service).</summary>
    public static string ServicePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SelvaTermica", "config.json");

    /// <summary>Config used by the app when it runs its own simulated engine.</summary>
    public static string DemoPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SelvaTermica", "demo-config.json");

    public static SelvaConfig Load(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                var cfg = JsonSerializer.Deserialize<SelvaConfig>(File.ReadAllText(path), Json.Options);
                if (cfg is not null) { ConfigMigration.Apply(cfg); return cfg.Sanitize(); }
            }
        }
        catch (Exception)
        {
            // A broken file must never stop fan control: keep a copy and fall back to defaults.
            try { File.Copy(path, path + ".broken", true); } catch { }
        }
        return DefaultBuild.Create().Sanitize();
    }

    /// <summary>Writes atomically: a crash mid-write leaves the previous file intact.</summary>
    public static void Save(string path, SelvaConfig cfg)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(cfg, Json.Pretty));
        File.Move(tmp, path, true);
    }
}
