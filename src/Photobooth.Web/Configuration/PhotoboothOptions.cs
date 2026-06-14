using Photobooth.Shared;

namespace Photobooth.Web.Configuration;

/// <summary>
/// Configuration options for the photobooth application.
/// </summary>
public sealed class PhotoboothOptions
{
    public const string SectionName = "Photobooth";

    /// <summary>
    /// Event title displayed on the start screen.
    /// </summary>
    public string EventTitle { get; set; } = "Photobooth";

    /// <summary>
    /// Event subtitle displayed on the start screen.
    /// </summary>
    public string EventSubtitle { get; set; } = "Welcome!";

    /// <summary>
    /// Directory for storing data files (data.json).
    /// </summary>
    public string DataDirectory { get; set; } = "./data";

    /// <summary>
    /// Directory for storing full-size captured images.
    /// </summary>
    public string ImagesDirectory { get; set; } = "./wwwroot/images";

    /// <summary>
    /// Directory for storing thumbnail images.
    /// </summary>
    public string ThumbsDirectory { get; set; } = "./wwwroot/thumbs";

    /// <summary>
    /// Directory for storing display-size images for gallery viewing.
    /// </summary>
    public string DisplaysDirectory { get; set; } = "./wwwroot/display";

    /// <summary>
    /// Directory for storing RAW camera files.
    /// </summary>
    public string RawsDirectory { get; set; } = "./data/raws";

    /// <summary>
    /// Directory for storing soft-deleted images.
    /// </summary>
    public string DeletedDirectory { get; set; } = "./data/_deleted_";

    /// <summary>
    /// Width of generated thumbnails in pixels.
    /// </summary>
    public int ThumbnailWidth { get; set; } = 500;

    /// <summary>
    /// Width of display images for gallery viewing in pixels.
    /// </summary>
    public int DisplayWidth { get; set; } = 1920;

    /// <summary>
    /// Auto-reset timeout in seconds. Returns to start screen after inactivity.
    /// </summary>
    public int AutoResetTimeoutSeconds { get; set; } = 90;

    /// <summary>
    /// Number of seconds for the countdown before capture.
    /// </summary>
    public int CountdownSeconds { get; set; } = 5;

    /// <summary>
    /// Enable print functionality.
    /// </summary>
    public bool EnablePrint { get; set; } = true;

    /// <summary>
    /// Enable QR code functionality.
    /// </summary>
    public bool EnableQr { get; set; } = true;

    /// <summary>
    /// Enable delete functionality in gallery.
    /// </summary>
    public bool EnableDelete { get; set; } = true;

    /// <summary>
    /// Enable live view streaming during countdown.
    /// </summary>
    public bool EnableLiveView { get; set; } = true;

    /// <summary>
    /// Show newest images first in gallery.
    /// </summary>
    public bool GalleryNewestFirst { get; set; } = true;

    /// <summary>
    /// Development mode - uses mock camera service.
    /// </summary>
    public bool DevelopmentMode { get; set; }

    /// <summary>
    /// Language code for UI localization (e.g., "de", "en").
    /// </summary>
    public string Language { get; set; } = "de";

    /// <summary>Enable the background-replacement (greenscreen) feature.</summary>
    public bool EnableBackgrounds { get; set; } = true;

    /// <summary>Directory holding operator-provided backdrop images.</summary>
    public string BackgroundsDirectory { get; set; } = "./data/backgrounds";

    /// <summary>Directory for the internal alpha-matte cache (regenerable).</summary>
    public string MattesDirectory { get; set; } = "./data/matte";

    /// <summary>Default foreground/background harmonization settings (operator-tunable).</summary>
    public HarmonizationOptions Harmonization { get; set; } = new();
}

/// <summary>Operator defaults for compositing harmonization. Strengths clamped to [0,1] when read.</summary>
public sealed class HarmonizationOptions
{
    public bool Enabled { get; set; } = true;
    public bool LightWrap { get; set; } = true;
    public double LightWrapStrength { get; set; } = 0.5;
    public bool ColorMatch { get; set; } = true;
    public double ColorMatchStrength { get; set; } = 0.5;

    /// <summary>Maps to the shared DTO with strengths clamped to [0,1].</summary>
    public HarmonizationSettings ToSettings() => new()
    {
        Enabled = Enabled,
        LightWrap = LightWrap,
        LightWrapStrength = Math.Clamp(LightWrapStrength, 0, 1),
        ColorMatch = ColorMatch,
        ColorMatchStrength = Math.Clamp(ColorMatchStrength, 0, 1),
    };
}
