using Microsoft.Extensions.Options;
using Photobooth.Web.Configuration;
using Photobooth.Web.Infrastructure.Storage;

namespace Photobooth.Web.Infrastructure.Images;

/// <summary>
/// Service for gallery operations.
/// </summary>
public sealed class GalleryService : IGalleryService
{
    private readonly IImageRepository _repository;
    private readonly PhotoboothOptions _options;
    private readonly ILogger<GalleryService> _logger;

    public GalleryService(
        IImageRepository repository,
        IOptions<PhotoboothOptions> options,
        ILogger<GalleryService> logger)
    {
        _repository = repository;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<IReadOnlyList<ImageMetadata>> GetAllImagesAsync(
        bool newestFirst = true,
        CancellationToken ct = default)
    {
        var fileNames = await _repository.GetAllFileNamesAsync(ct);

        var images = fileNames
            .Select(ImageMetadata.FromFileName)
            .ToList();

        // Sort by capture date
        if (newestFirst)
        {
            images = images.OrderByDescending(i => i.CapturedAt).ToList();
        }
        else
        {
            images = images.OrderBy(i => i.CapturedAt).ToList();
        }

        _logger.LogDebug("Retrieved {Count} images from gallery", images.Count);
        return images;
    }

    public async Task<ImageMetadata?> GetImageAsync(string fileName, CancellationToken ct = default)
    {
        var fileNames = await _repository.GetAllFileNamesAsync(ct);

        if (fileNames.Contains(fileName))
        {
            return ImageMetadata.FromFileName(fileName);
        }

        return null;
    }

    public async Task<int> GetImageCountAsync(CancellationToken ct = default)
    {
        var fileNames = await _repository.GetAllFileNamesAsync(ct);
        return fileNames.Count;
    }
}
