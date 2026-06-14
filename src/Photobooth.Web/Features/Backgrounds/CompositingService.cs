using Microsoft.Extensions.Options;
using Photobooth.Shared;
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

    public async Task ApplyAsync(string baseFileName, string backgroundId, HarmonizationSettings settings, CancellationToken ct = default)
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

        using var composite = Compose(original, matte, backdrop, settings);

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

    /// <summary>
    /// Size-agnostic composite: optional Reinhard color match on the foreground, alpha blend,
    /// optional light wrap. With <see cref="HarmonizationSettings.Enabled"/> false this is a
    /// plain alpha blend identical to the legacy path.
    /// </summary>
    internal static Image<Rgb24> Compose(Image<Rgb24> fg, Image<L8> matte, Image<Rgb24> bg, HarmonizationSettings h)
    {
        int w = fg.Width, hgt = fg.Height;

        // Foreground buffer we may color-correct in place.
        var corrected = fg.Clone();
        try
        {
            if (h.Enabled && h.ColorMatch && h.ColorMatchStrength > 0)
                ApplyColorMatch(corrected, matte, bg, h.ColorMatchStrength);

            var composite = new Image<Rgb24>(w, hgt);
            for (int y = 0; y < hgt; y++)
                for (int x = 0; x < w; x++)
                {
                    float a = matte[x, y].PackedValue / 255f;
                    var f = corrected[x, y];
                    var b = bg[x, y];
                    composite[x, y] = new Rgb24(
                        (byte)(f.R * a + b.R * (1 - a)),
                        (byte)(f.G * a + b.G * (1 - a)),
                        (byte)(f.B * a + b.B * (1 - a)));
                }

            if (h.Enabled && h.LightWrap && h.LightWrapStrength > 0)
                ApplyLightWrap(composite, matte, bg, h.LightWrapStrength);

            return composite;
        }
        finally { corrected.Dispose(); }
    }

    // Implemented in Task 5.
    private static void ApplyColorMatch(Image<Rgb24> fg, Image<L8> matte, Image<Rgb24> bg, double strength) { }
    // Implemented in Task 5.
    private static void ApplyLightWrap(Image<Rgb24> composite, Image<L8> matte, Image<Rgb24> bg, double strength) { }

    public Task<byte[]> PreviewAsync(string baseFileName, string backgroundId, HarmonizationSettings settings, int maxWidth, CancellationToken ct = default)
        => throw new NotImplementedException();
}
