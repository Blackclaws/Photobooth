using Microsoft.Extensions.Options;
using Photobooth.Shared;
using Photobooth.Web.Configuration;

namespace Photobooth.Web.Features.Backgrounds;

public sealed class BackgroundCatalog : IBackgroundCatalog
{
    private static readonly string[] Extensions = { ".jpg", ".jpeg", ".png", ".webp" };
    private readonly PhotoboothOptions _options;
    private readonly ILogger<BackgroundCatalog> _logger;

    public BackgroundCatalog(IOptions<PhotoboothOptions> options, ILogger<BackgroundCatalog> logger)
    {
        _options = options.Value;
        _logger = logger;
    }

    public IReadOnlyList<BackgroundInfo> List()
    {
        var dir = _options.BackgroundsDirectory;
        if (!Directory.Exists(dir)) return [];
        return Directory.EnumerateFiles(dir)
            .Where(f => Extensions.Contains(Path.GetExtension(f).ToLowerInvariant()))
            .Select(Path.GetFileName)
            .Where(f => f is not null)
            .Cast<string>()
            .OrderBy(f => f)
            .Select(f => new BackgroundInfo
            {
                Id = f,
                Name = Path.GetFileNameWithoutExtension(f),
                ThumbnailUrl = $"/api/backgrounds/{Uri.EscapeDataString(f)}/thumb",
            })
            .ToList();
    }

    public string? ResolveFullPath(string id)
    {
        var sanitized = Path.GetFileName(id);
        if (string.IsNullOrEmpty(sanitized) || sanitized != id) return null;
        var path = Path.GetFullPath(Path.Combine(_options.BackgroundsDirectory, sanitized));
        return File.Exists(path) ? path : null;
    }
}
