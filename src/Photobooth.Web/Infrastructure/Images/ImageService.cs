using Microsoft.Extensions.Options;
using Photobooth.Web.Configuration;
using Photobooth.Web.Infrastructure.Matting;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Processing;

namespace Photobooth.Web.Infrastructure.Images;

/// <summary>
/// Service for image processing operations using ImageSharp.
/// </summary>
public sealed class ImageService : IImageService
{
    private readonly PhotoboothOptions _options;
    private readonly IMatteQueue _matteQueue;
    private readonly ILogger<ImageService> _logger;

    public ImageService(
        IOptions<PhotoboothOptions> options,
        IMatteQueue matteQueue,
        ILogger<ImageService> logger)
    {
        _options = options.Value;
        _matteQueue = matteQueue;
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

        // Only resize if image is larger than target
        if (image.Width > maxWidth)
        {
            var ratio = (double)maxWidth / image.Width;
            var newHeight = (int)(image.Height * ratio);
            image.Mutate(x => x.Resize(maxWidth, newHeight));
        }

        await image.SaveAsJpegAsync(thumbPath, ct);

        _logger.LogInformation("Generated thumbnail: {ThumbPath} ({Width}x{Height})",
            thumbPath, image.Width, image.Height);

        return thumbPath;
    }

    public async Task<string> GenerateDisplayImageAsync(
        string sourceImagePath,
        int maxWidth = 1920,
        CancellationToken ct = default)
    {
        var fileName = Path.GetFileName(sourceImagePath);
        var displayPath = Path.Combine(_options.DisplaysDirectory, fileName);

        _logger.LogDebug("Generating display image for {Source} -> {Display}", sourceImagePath, displayPath);

        using var image = await Image.LoadAsync(sourceImagePath, ct);

        // Only resize if image is larger than target
        if (image.Width > maxWidth)
        {
            var ratio = (double)maxWidth / image.Width;
            var newHeight = (int)(image.Height * ratio);
            image.Mutate(x => x.Resize(maxWidth, newHeight));
        }

        await image.SaveAsJpegAsync(displayPath, ct);

        _logger.LogInformation("Generated display image: {DisplayPath} ({Width}x{Height})",
            displayPath, image.Width, image.Height);

        return displayPath;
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

        // Generate thumbnail and display image in parallel
        var thumbTask = GenerateThumbnailAsync(finalJpegPath, _options.ThumbnailWidth, ct);
        var displayTask = GenerateDisplayImageAsync(finalJpegPath, _options.DisplayWidth, ct);

        await Task.WhenAll(thumbTask, displayTask);

        // Kick off background matte computation (fire-and-forget; never blocks capture).
        _matteQueue.Enqueue(newFileName);

        return new ImageMetadata
        {
            FileName = newFileName,
            CapturedAt = DateTime.Now,
            ThumbnailPath = thumbTask.Result,
            RawPath = finalRawPath
        };
    }

    public string GetImageUrl(string fileName) => $"/api/images/{fileName}";

    public string GetThumbnailUrl(string fileName) => $"/api/thumbs/{fileName}";

    public string GetDisplayUrl(string fileName) => $"/api/display/{fileName}";

    public Task DeleteImageAsync(string fileName, CancellationToken ct = default)
    {
        var imagePath = Path.Combine(_options.ImagesDirectory, fileName);
        var thumbPath = Path.Combine(_options.ThumbsDirectory, fileName);
        var displayPath = Path.Combine(_options.DisplaysDirectory, fileName);
        var rawFileName = ImageMetadata.GetRawFileName(fileName);
        var rawPath = Path.Combine(_options.RawsDirectory, rawFileName);

        // Move full-size image and RAW to deleted folder (soft delete)
        var deletedImagePath = Path.Combine(_options.DeletedDirectory, fileName);
        var deletedRawPath = Path.Combine(_options.DeletedDirectory, rawFileName);

        if (File.Exists(imagePath))
        {
            File.Move(imagePath, deletedImagePath, overwrite: true);
            _logger.LogInformation("Soft-deleted image: {Path} -> {DeletedPath}", imagePath, deletedImagePath);
        }

        if (File.Exists(rawPath))
        {
            File.Move(rawPath, deletedRawPath, overwrite: true);
            _logger.LogDebug("Soft-deleted RAW: {Path} -> {DeletedPath}", rawPath, deletedRawPath);
        }

        // Delete derived images (can be regenerated if needed)
        if (File.Exists(thumbPath))
        {
            File.Delete(thumbPath);
            _logger.LogDebug("Deleted thumbnail: {Path}", thumbPath);
        }

        if (File.Exists(displayPath))
        {
            File.Delete(displayPath);
            _logger.LogDebug("Deleted display image: {Path}", displayPath);
        }

        // Greenscreen artifacts (all regenerable) - hard delete.
        var compositeName = ImageVariants.CompositeFileName(fileName);
        foreach (var derivedDir in new[] { _options.ImagesDirectory, _options.ThumbsDirectory, _options.DisplaysDirectory })
        {
            var cp = Path.Combine(derivedDir, compositeName);
            if (File.Exists(cp)) File.Delete(cp);
        }
        var mattePath = Path.Combine(_options.MattesDirectory, Path.ChangeExtension(fileName, ".png"));
        if (File.Exists(mattePath)) File.Delete(mattePath);
        var sidecar = Path.Combine(_options.DataDirectory, "backgrounds", Path.ChangeExtension(fileName, ".json"));
        if (File.Exists(sidecar)) File.Delete(sidecar);

        return Task.CompletedTask;
    }
}
