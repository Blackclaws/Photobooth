namespace Photobooth.Web.Configuration;

/// <summary>
/// Configuration options for cloud sharing (QR codes).
/// </summary>
public sealed class CloudShareOptions
{
    public const string SectionName = "CloudShare";

    /// <summary>
    /// Base URL for the cloud share. QR codes will link to this URL.
    /// </summary>
    public string ShareUrl { get; set; } = "https://your-cloud.example.com/share/photos";
}
