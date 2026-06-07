using Microsoft.Extensions.Options;
using Photobooth.Web.Configuration;
using Photobooth.Web.Infrastructure.Images;
using Photobooth.Web.Infrastructure.Matting;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace Photobooth.Web.Features.Backgrounds;

public sealed class CompositingService : ICompositingService
{
    private readonly IMatteService _matte;
    private readonly IBackgroundCatalog _catalog;
    private readonly IBackgroundSelectionStore _store;
    private readonly IImageService _imageService;
    private readonly PhotoboothOptions _options;
    private readonly ILogger<CompositingService> _logger;

    public CompositingService(
        IMatteService matte,
        IBackgroundCatalog catalog,
        IBackgroundSelectionStore store,
        IImageService imageService,
        IOptions<PhotoboothOptions> options,
        ILogger<CompositingService> logger)
    {
        _matte = matte;
        _catalog = catalog;
        _store = store;
        _imageService = imageService;
        _options = options.Value;
        _logger = logger;
    }

    public async Task ApplyAsync(string baseFileName, string backgroundId, CancellationToken ct = default)
    {
        var backdropPath = _catalog.ResolveFullPath(backgroundId)
            ?? throw new FileNotFoundException($"Background not found: {backgroundId}");
        var mattePath = await _matte.EnsureMatteAsync(baseFileName, ct);
        var originalPath = Path.Combine(_options.ImagesDirectory, baseFileName);

        using var original = await Image.LoadAsync<Rgb24>(originalPath, ct);
        int w = original.Width, h = original.Height;

        using var matte = await Image.LoadAsync<L8>(mattePath, ct);
        if (matte.Width != w || matte.Height != h)
            matte.Mutate(c => c.Resize(w, h, KnownResamplers.Bicubic));

        using var backdrop = await Image.LoadAsync<Rgb24>(backdropPath, ct);
        // Aspect-fill (cover) the backdrop to the original canvas.
        backdrop.Mutate(c => c.Resize(new ResizeOptions
        {
            Size = new Size(w, h),
            Mode = ResizeMode.Crop,
            Position = AnchorPositionMode.Center,
            Sampler = KnownResamplers.Bicubic,
        }));

        using var composite = new Image<Rgb24>(w, h);
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                float a = matte[x, y].PackedValue / 255f;
                var fg = original[x, y];
                var bg = backdrop[x, y];
                composite[x, y] = new Rgb24(
                    (byte)(fg.R * a + bg.R * (1 - a)),
                    (byte)(fg.G * a + bg.G * (1 - a)),
                    (byte)(fg.B * a + bg.B * (1 - a)));
            }
        }

        var compositeName = ImageVariants.CompositeFileName(baseFileName);
        var compositePath = Path.Combine(_options.ImagesDirectory, compositeName);
        await composite.SaveAsJpegAsync(compositePath, ct);

        // Regenerate derived images for the composite (same filename in their dirs).
        await _imageService.GenerateThumbnailAsync(compositePath, _options.ThumbnailWidth, ct);
        await _imageService.GenerateDisplayImageAsync(compositePath, _options.DisplayWidth, ct);

        _store.Save(baseFileName, backgroundId);
        _logger.LogInformation("Applied background {Bg} to {File}", backgroundId, baseFileName);
    }

    public Task RemoveAsync(string baseFileName, CancellationToken ct = default)
    {
        var compositeName = ImageVariants.CompositeFileName(baseFileName);
        foreach (var dir in new[] { _options.ImagesDirectory, _options.ThumbsDirectory, _options.DisplaysDirectory })
        {
            var p = Path.Combine(dir, compositeName);
            if (File.Exists(p)) File.Delete(p);
        }
        _store.Delete(baseFileName);
        _logger.LogInformation("Removed background from {File}", baseFileName);
        return Task.CompletedTask;
    }
}
