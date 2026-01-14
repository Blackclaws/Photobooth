using Microsoft.Extensions.Options;
using Photobooth.Web.Configuration;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Processing;

namespace Photobooth.Web.Infrastructure.Images;

/// <summary>
/// Service for image processing operations using ImageSharp.
/// </summary>
public sealed class ImageService : IImageService
{
    private readonly PhotoboothOptions _options;
    private readonly ILogger<ImageService> _logger;

    public ImageService(
        IOptions<PhotoboothOptions> options,
        ILogger<ImageService> logger)
    {
        _options = options.Value;
        _logger = logger;
    }

    public async Task<string> GenerateThumbnailAsync(
        string sourceImagePath,
        int maxWidth = 500,
        CancellationToken ct = default)
    {
        var fileName = Path.GetFileName(sourceImagePath);
        var thumbPath = Path.Combine(_options.ThumbsDirectory, fileName);

        _logger.LogDebug("Generating thumbnail for {Source} -> {Thumb}", sourceImagePath, thumbPath);

        using var image = await Image.LoadAsync(sourceImagePath, ct);

        // Calculate proportional height
        var ratio = (double)maxWidth / image.Width;
        var newHeight = (int)(image.Height * ratio);

        image.Mutate(x => x.Resize(maxWidth, newHeight));

        await image.SaveAsJpegAsync(thumbPath, ct);

        _logger.LogInformation("Generated thumbnail: {ThumbPath} ({Width}x{Height})",
            thumbPath, maxWidth, newHeight);

        return thumbPath;
    }

    public async Task<ImageMetadata> ProcessCapturedImageAsync(
        string jpegPath,
        string? rawPath,
        CancellationToken ct = default)
    {
        // Generate new filename based on timestamp
        var newFileName = ImageMetadata.GenerateFileName();
        var finalJpegPath = Path.Combine(_options.ImagesDirectory, newFileName);

        _logger.LogDebug("Processing captured image: {Source} -> {Dest}", jpegPath, finalJpegPath);

        // Move JPEG to images directory
        if (File.Exists(jpegPath))
        {
            File.Move(jpegPath, finalJpegPath, overwrite: true);
            _logger.LogInformation("Moved JPEG to: {Path}", finalJpegPath);
        }
        else
        {
            throw new FileNotFoundException($"Source JPEG not found: {jpegPath}");
        }

        // Move RAW file if present
        string? finalRawPath = null;
        if (!string.IsNullOrEmpty(rawPath) && File.Exists(rawPath))
        {
            var rawFileName = ImageMetadata.GetRawFileName(newFileName);
            finalRawPath = Path.Combine(_options.RawsDirectory, rawFileName);
            File.Move(rawPath, finalRawPath, overwrite: true);
            _logger.LogInformation("Moved RAW to: {Path}", finalRawPath);
        }

        // Generate thumbnail
        var thumbPath = await GenerateThumbnailAsync(finalJpegPath, _options.ThumbnailWidth, ct);

        return new ImageMetadata
        {
            FileName = newFileName,
            CapturedAt = DateTime.Now,
            ThumbnailPath = thumbPath,
            RawPath = finalRawPath
        };
    }

    public string GetImageUrl(string fileName) => $"/api/images/{fileName}";

    public string GetThumbnailUrl(string fileName) => $"/api/thumbs/{fileName}";

    public Task DeleteImageAsync(string fileName, CancellationToken ct = default)
    {
        var imagePath = Path.Combine(_options.ImagesDirectory, fileName);
        var thumbPath = Path.Combine(_options.ThumbsDirectory, fileName);
        var rawPath = Path.Combine(_options.RawsDirectory, ImageMetadata.GetRawFileName(fileName));

        if (File.Exists(imagePath))
        {
            File.Delete(imagePath);
            _logger.LogInformation("Deleted image: {Path}", imagePath);
        }

        if (File.Exists(thumbPath))
        {
            File.Delete(thumbPath);
            _logger.LogDebug("Deleted thumbnail: {Path}", thumbPath);
        }

        if (File.Exists(rawPath))
        {
            File.Delete(rawPath);
            _logger.LogDebug("Deleted RAW: {Path}", rawPath);
        }

        return Task.CompletedTask;
    }
}
