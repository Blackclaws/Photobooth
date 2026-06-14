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

        _store.Save(baseFileName, backgroundId, settings);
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

    private static void ApplyColorMatch(Image<Rgb24> fg, Image<L8> matte, Image<Rgb24> bg, double strength)
    {
        int w = fg.Width, h = fg.Height;

        // Foreground stats over subject pixels (alpha > 0.5), background stats over all pixels.
        var fgStat = new RunningStat();
        var bgStat = new RunningStat();
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var (bl, ba, bb) = LabColor.RgbToLab(bg[x, y]);
                bgStat.Add(bl, ba, bb);
                if (matte[x, y].PackedValue > 127)
                {
                    var (fl, fa, fb) = LabColor.RgbToLab(fg[x, y]);
                    fgStat.Add(fl, fa, fb);
                }
            }

        if (fgStat.Count == 0 || bgStat.Count == 0) return;

        var (fMeanL, fMeanA, fMeanB) = fgStat.Mean();
        var (fStdL, fStdA, fStdB) = fgStat.Std();
        var (bMeanL, bMeanA, bMeanB) = bgStat.Mean();
        var (bStdL, bStdA, bStdB) = bgStat.Std();

        double sL = fStdL > 1e-4 ? bStdL / fStdL : 1.0;
        double sA = fStdA > 1e-4 ? bStdA / fStdA : 1.0;
        double sB = fStdB > 1e-4 ? bStdB / fStdB : 1.0;

        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                if (matte[x, y].PackedValue == 0) continue; // skip pure background pixels
                var (l, a, b) = LabColor.RgbToLab(fg[x, y]);
                double tL = (l - fMeanL) * sL + bMeanL;
                double tA = (a - fMeanA) * sA + bMeanA;
                double tB = (b - fMeanB) * sB + bMeanB;
                // Lerp toward the transferred color by strength.
                double oL = l + (tL - l) * strength;
                double oA = a + (tA - a) * strength;
                double oB = b + (tB - b) * strength;
                fg[x, y] = LabColor.LabToRgb(oL, oA, oB);
            }
    }

    private static void ApplyLightWrap(Image<Rgb24> composite, Image<L8> matte, Image<Rgb24> bg, double strength)
    {
        int w = composite.Width, h = composite.Height;

        // Blurred copy of the backdrop provides the wrap color.
        using var blurred = bg.Clone();
        float radius = Math.Max(2f, Math.Min(w, h) / 100f);
        blurred.Mutate(c => c.GaussianBlur(radius));

        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float a = matte[x, y].PackedValue / 255f;
                if (a <= 0.05f || a >= 0.95f) continue; // edge band only
                // Peak at mid-band; 4*a*(1-a) peaks at a=0.5.
                float f = (float)(4.0 * a * (1.0 - a) * strength);
                var c = composite[x, y];
                var bWrap = blurred[x, y];
                composite[x, y] = new Rgb24(
                    (byte)Math.Min(255, c.R + bWrap.R * f),
                    (byte)Math.Min(255, c.G + bWrap.G * f),
                    (byte)Math.Min(255, c.B + bWrap.B * f));
            }
    }

    private struct RunningStat
    {
        private double _sumL, _sumA, _sumB, _sqL, _sqA, _sqB;
        public int Count { get; private set; }

        public void Add(double l, double a, double b)
        {
            _sumL += l; _sumA += a; _sumB += b;
            _sqL += l * l; _sqA += a * a; _sqB += b * b;
            Count++;
        }
        public (double, double, double) Mean() => (_sumL / Count, _sumA / Count, _sumB / Count);
        public (double, double, double) Std()
        {
            double n = Count;
            double vL = Math.Max(0, _sqL / n - (_sumL / n) * (_sumL / n));
            double vA = Math.Max(0, _sqA / n - (_sumA / n) * (_sumA / n));
            double vB = Math.Max(0, _sqB / n - (_sumB / n) * (_sumB / n));
            return (Math.Sqrt(vL), Math.Sqrt(vA), Math.Sqrt(vB));
        }
    }

    /// <summary>
    /// Renders a downscaled composite for live preview. No disk writes, no thumbnail/display regen.
    /// Color stats are computed at the reduced size, so the preview is an approximation of the
    /// full-resolution Apply result.
    /// </summary>
    public async Task<byte[]> PreviewAsync(string baseFileName, string backgroundId, HarmonizationSettings settings, int maxWidth, CancellationToken ct = default)
    {
        var backdropPath = _catalog.ResolveFullPath(backgroundId)
            ?? throw new FileNotFoundException($"Background not found: {backgroundId}");
        var mattePath = await _matte.EnsureMatteAsync(baseFileName, ct);
        var originalPath = Path.Combine(_options.ImagesDirectory, baseFileName);

        using var original = await Image.LoadAsync<Rgb24>(originalPath, ct);
        int fullW = original.Width, fullH = original.Height;
        int w = Math.Min(maxWidth, fullW);
        int h = (int)Math.Round((double)fullH / fullW * w);
        if (w < 1 || h < 1) { w = fullW; h = fullH; }

        if (original.Width != w) original.Mutate(c => c.Resize(w, h, KnownResamplers.Bicubic));

        using var matte = await Image.LoadAsync<L8>(mattePath, ct);
        matte.Mutate(c => c.Resize(w, h, KnownResamplers.Bicubic));

        using var backdrop = await Image.LoadAsync<Rgb24>(backdropPath, ct);
        backdrop.Mutate(c => c.Resize(new ResizeOptions
        {
            Size = new Size(w, h),
            Mode = ResizeMode.Crop,
            Position = AnchorPositionMode.Center,
            Sampler = KnownResamplers.Bicubic,
        }));

        using var composite = Compose(original, matte, backdrop, settings);
        using var ms = new MemoryStream();
        await composite.SaveAsJpegAsync(ms, ct);
        return ms.ToArray();
    }
}
