namespace Photobooth.Web.Infrastructure.Images;

/// <summary>
/// Service for gallery operations.
/// </summary>
public interface IGalleryService
{
    /// <summary>
    /// Gets all images for display in the gallery.
    /// </summary>
    /// <param name="newestFirst">If true, returns newest images first.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<IReadOnlyList<ImageMetadata>> GetAllImagesAsync(
        bool newestFirst = true,
        CancellationToken ct = default);

    /// <summary>
    /// Gets a single image by filename.
    /// </summary>
    Task<ImageMetadata?> GetImageAsync(string fileName, CancellationToken ct = default);

    /// <summary>
    /// Gets the total count of images.
    /// </summary>
    Task<int> GetImageCountAsync(CancellationToken ct = default);
}
