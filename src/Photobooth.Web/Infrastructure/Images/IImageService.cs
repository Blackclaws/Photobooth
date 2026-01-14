namespace Photobooth.Web.Infrastructure.Images;

/// <summary>
/// Service for image processing operations.
/// </summary>
public interface IImageService
{
    /// <summary>
    /// Generates a thumbnail for the given image.
    /// </summary>
    /// <param name="sourceImagePath">Full path to the source image.</param>
    /// <param name="maxWidth">Maximum width of the thumbnail.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>Path to the generated thumbnail.</returns>
    Task<string> GenerateThumbnailAsync(
        string sourceImagePath,
        int maxWidth = 500,
        CancellationToken ct = default);

    /// <summary>
    /// Processes a captured image - moves files to final locations and generates thumbnail.
    /// </summary>
    /// <param name="jpegPath">Path to the captured JPEG file.</param>
    /// <param name="rawPath">Optional path to the captured RAW file.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>Metadata for the processed image.</returns>
    Task<ImageMetadata> ProcessCapturedImageAsync(
        string jpegPath,
        string? rawPath,
        CancellationToken ct = default);

    /// <summary>
    /// Gets the URL for serving an image.
    /// </summary>
    string GetImageUrl(string fileName);

    /// <summary>
    /// Gets the URL for serving a thumbnail.
    /// </summary>
    string GetThumbnailUrl(string fileName);

    /// <summary>
    /// Deletes an image and its associated files.
    /// </summary>
    Task DeleteImageAsync(string fileName, CancellationToken ct = default);
}
