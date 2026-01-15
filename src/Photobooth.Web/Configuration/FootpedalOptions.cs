namespace Photobooth.Web.Configuration;

/// <summary>
/// Configuration options for footpedal input device.
/// </summary>
public sealed class FootpedalOptions
{
    public const string SectionName = "Footpedal";

    /// <summary>
    /// Enable footpedal input monitoring.
    /// </summary>
    public bool Enabled { get; set; } = false;

    /// <summary>
    /// Linux input device path (e.g., "/dev/input/event0").
    /// Use 'ls /dev/input/by-id/' or 'evtest' to find the correct device.
    /// </summary>
    public string? InputDevicePath { get; set; }

    /// <summary>
    /// Debounce interval in milliseconds to prevent rapid repeated captures.
    /// </summary>
    public int DebounceMs { get; set; } = 1000;
}
