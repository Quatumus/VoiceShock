namespace VoiceShock.Models;

public class GpuDevice
{
    public string Name { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty; // "Integrated", "Discrete", "CPU"
    public int MemoryMB { get; set; }
    public string Vendor { get; set; } = string.Empty; // "AMD", "NVIDIA", "Intel"
    public bool IsAvailable { get; set; }

    /// <summary>
    /// True when the device reports any device-local memory. Used to show the memory
    /// label in the device dropdown (CPU entries report 0 MB).
    /// </summary>
    public bool HasMemory => MemoryMB > 0;

    /// <summary>
    /// The Vulkan physical device index for this device. Passed to Whisper.net as GpuDevice.
    /// -1 for entries that are not a Vulkan device (e.g. CPU).
    /// </summary>
    public int Index { get; set; } = -1;

    public override string ToString()
    {
        return $"{Name} ({Type}, {MemoryMB}MB)";
    }
}
