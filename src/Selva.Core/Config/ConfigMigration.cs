namespace Selva.Core.Config;

/// <summary>Upgrades a saved configuration to the current layout without losing what the user changed.</summary>
public static class ConfigMigration
{
    public const int Current = 2;

    static readonly string[] V1Positions = { "front-1", "front-2", "rear-1", "top-1", "pump", "gpu" };
    static readonly string[] V1Names = { "Frontal superior", "Frontal inferior", "Trasero", "Radiador H55", "Bomba H55", "Ventiladores GPU" };

    /// <summary>Returns true when the configuration changed.</summary>
    public static bool Apply(SelvaConfig cfg)
    {
        if (cfg.Version >= Current) return false;
        if (cfg.Version < 2) FromV1(cfg);
        cfg.Version = Current;
        return true;
    }

    /// <summary>
    /// Version 1 assumed two front intakes, a rear fan and the radiator on the roof. The PC really has
    /// the radiator fan in the upper front slot, one front intake below it, two roof exhausts and no
    /// rear fan. Only the untouched v1 layout is rebuilt; a layout the user edited is left alone.
    /// </summary>
    static void FromV1(SelvaConfig cfg)
    {
        bool untouched = cfg.Fans.Count == V1Positions.Length
                         && V1Positions.Zip(V1Names).All(p => cfg.Fan(p.First)?.Name == p.Second);
        if (!untouched) return;

        var old = cfg.Fans.ToDictionary(f => f.Position);
        var fresh = DefaultBuild.Create();
        // The header that the v1 "Frontal superior" was on drives the fan in that spot: the radiator fan.
        fresh.Fan("front-1")!.ChannelId = old["front-1"].ChannelId;
        fresh.Fan("front-3")!.ChannelId = old["front-2"].ChannelId;
        // Pump and GPU keep everything, settings and header.
        fresh.Fans[fresh.Fans.FindIndex(f => f.Position == "pump")] = old["pump"];
        fresh.Fans[fresh.Fans.FindIndex(f => f.Position == "gpu")] = old["gpu"];

        cfg.Fans = fresh.Fans;
        var active = cfg.ActiveProfile;
        cfg.Profiles = DefaultBuild.Profiles(cfg.Fans);
        if (active is not null && cfg.Profiles.Any(p => p.Name == active)) DefaultBuild.ApplyProfile(cfg, active);
        // The roof fans have no header yet and the old rear/top headers read 0 rpm: sort it out with real speeds.
        cfg.ReassignPending = true;
    }
}
