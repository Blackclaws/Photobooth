using System.Globalization;

namespace Photobooth.Web.Infrastructure.Images;

/// <summary>
/// Represents metadata for a captured photo.
/// </summary>
public sealed record ImageMetadata
{
    /// <summary>
    /// The filename of the image (e.g., "20250114_143652.jpg").
    /// </summary>
    public required string FileName { get; init; }

    /// <summary>
    /// When the photo was captured.
    /// </summary>
    public required DateTime CapturedAt { get; init; }

    /// <summary>
    /// Path to the thumbnail image, if available.
    /// </summary>
    public string? ThumbnailPath { get; init; }

    /// <summary>
    /// Path to the RAW file, if available.
    /// </summary>
    public string? RawPath { get; init; }

    /// <summary>
    /// URL path to the full-size image for serving.
    /// </summary>
    public string ImageUrl => $"/api/images/{FileName}";

    /// <summary>
    /// URL path to the thumbnail for serving.
    /// </summary>
    public string ThumbnailUrl => $"/api/thumbs/{FileName}";

    /// <summary>
    /// URL path to the display-size image for gallery viewing.
    /// </summary>
    public string DisplayUrl => $"/api/display/{FileName}";

    /// <summary>
    /// Creates ImageMetadata from a timestamp-formatted filename.
    /// </summary>
    /// <param name="fileName">Filename in format "yyyyMMdd_HHmmss.jpg"</param>
    public static ImageMetadata FromFileName(string fileName)
    {
        var nameWithoutExtension = Path.GetFileNameWithoutExtension(fileName);

        if (DateTime.TryParseExact(
            nameWithoutExtension,
            "yyyyMMdd_HHmmss",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out var capturedAt))
        {
            return new ImageMetadata
            {
                FileName = fileName,
                CapturedAt = capturedAt
            };
        }

        // Fallback for non-standard filenames
        return new ImageMetadata
        {
            FileName = fileName,
            CapturedAt = DateTime.MinValue
        };
    }

    /// <summary>
    /// Generates a new filename based on the current timestamp.
    /// </summary>
    public static string GenerateFileName()
    {
        return $"{DateTime.Now:yyyyMMdd_HHmmss}.jpg";
    }

    /// <summary>
    /// Generates a RAW filename matching a JPG filename.
    /// </summary>
    public static string GetRawFileName(string jpgFileName, string rawExtension = ".nef")
    {
        return Path.ChangeExtension(jpgFileName, rawExtension);
    }
}
