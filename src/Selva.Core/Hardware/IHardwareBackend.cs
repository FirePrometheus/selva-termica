namespace Selva.Core.Hardware;

/// <summary>
/// The only layer that touches hardware. Everything above it works on sensor ids and duties,
/// so it can be tested against <see cref="SimulatedBackend"/>.
/// </summary>
public interface IHardwareBackend : IDisposable
{
    string Name { get; }
    bool IsSimulated { get; }
    /// <summary>Static inventory, read once. Notes are human-readable warnings (missing driver, etc.).</summary>
    MachineInfo Open();
    /// <summary>Refresh only the hardware belonging to the given update classes.</summary>
    void Update(IReadOnlyCollection<UpdateClass> due);
    float? Read(string sensorId);
    /// <summary>Takes software control of a channel and sets its duty (0–100).</summary>
    bool SetDuty(string channelId, double duty);
    /// <summary>Gives a channel back to the BIOS / driver default.</summary>
    void Restore(string channelId);
    void RestoreAll();
    /// <summary>
    /// What the PC reports about itself (CPU, board, GPU, RAM, disks). Slow (WMI): the engine calls it
    /// on a background thread after fan control is running. Simulated backends report nothing.
    /// </summary>
    List<DetectedPart> ReadInventory() => new();
}
