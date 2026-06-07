using Microsoft.Extensions.Options;
using Photobooth.Web.Configuration;

namespace Photobooth.Web.Infrastructure.Storage;

/// <summary>
/// Filesystem-based repository that scans the images directory directly.
/// The filesystem is the source of truth - no separate data file needed.
/// </summary>
public sealed class FileSystemImageRepository : IImageRepository
{
    private readonly string _imagesDirectory;
    private readonly ILogger<FileSystemImageRepository> _logger;

    public FileSystemImageRepository(
        IOptions<PhotoboothOptions> options,
        ILogger<FileSystemImageRepository> logger)
    {
        _imagesDirectory = options.Value.ImagesDirectory;
        _logger = logger;
    }

    public Task<IReadOnlyList<string>> GetAllFileNamesAsync(CancellationToken ct = default)
    {
        if (!Directory.Exists(_imagesDirectory))
        {
            _logger.LogDebug("Images directory does not exist: {Directory}", _imagesDirectory);
            return Task.FromResult<IReadOnlyList<string>>([]);
        }

        try
        {
            var files = Directory.GetFiles(_imagesDirectory, "*.jpg", SearchOption.TopDirectoryOnly)
                .Select(Path.GetFileName)
                .Where(f => f is not null && !Photobooth.Web.Infrastructure.Images.ImageVariants.IsComposite(f))
                .Cast<string>()
                .OrderByDescending(f => f) // Newest first (filenames are timestamp-based)
                .ToList();

            _logger.LogDebug("Found {Count} images in {Directory}", files.Count, _imagesDirectory);
            return Task.FromResult<IReadOnlyList<string>>(files);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to scan images directory: {Directory}", _imagesDirectory);
            return Task.FromResult<IReadOnlyList<string>>([]);
        }
    }

    /// <summary>
    /// No-op: files are written directly to disk by ImageService.
    /// This method exists only for interface compatibility.
    /// </summary>
    public Task AddAsync(string fileName, CancellationToken ct = default)
    {
        _logger.LogDebug("AddAsync called for {FileName} (no-op, filesystem is source of truth)", fileName);
        return Task.CompletedTask;
    }

    /// <summary>
    /// No-op: files are deleted directly from disk by ImageService.
    /// This method exists only for interface compatibility.
    /// </summary>
    public Task RemoveAsync(string fileName, CancellationToken ct = default)
    {
        _logger.LogDebug("RemoveAsync called for {FileName} (no-op, filesystem is source of truth)", fileName);
        return Task.CompletedTask;
    }

    /// <summary>
    /// No-op: clearing is not supported via this interface.
    /// This method exists only for interface compatibility.
    /// </summary>
    public Task ClearAsync(CancellationToken ct = default)
    {
        _logger.LogDebug("ClearAsync called (no-op, filesystem is source of truth)");
        return Task.CompletedTask;
    }
}
