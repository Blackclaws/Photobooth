using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using Photobooth.Web.Configuration;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace Photobooth.Web.Infrastructure.Matting;

public sealed class MatteService : IMatteService
{
    private readonly IOnnxSession _session;
    private readonly IMatteModel _model;
    private readonly PhotoboothOptions _photo;
    private readonly MattingOptions _matting;
    private readonly ILogger<MatteService> _logger;
    private readonly ConcurrentDictionary<string, MatteStatus> _status = new();

    public MatteService(
        IOnnxSession session,
        IMatteModel model,
        IOptions<PhotoboothOptions> photo,
        IOptions<MattingOptions> matting,
        ILogger<MatteService> logger)
    {
        _session = session;
        _model = model;
        _photo = photo.Value;
        _matting = matting.Value;
        _logger = logger;
    }

    public MatteStatus GetStatus(string baseFileName)
    {
        if (File.Exists(MattePath(baseFileName))) return MatteStatus.Ready;
        return _status.TryGetValue(baseFileName, out var s) ? s : MatteStatus.None;
    }

    private string MattePath(string baseFileName) =>
        Path.Combine(_photo.MattesDirectory, Path.ChangeExtension(baseFileName, ".png"));

    public async Task<string> EnsureMatteAsync(string baseFileName, CancellationToken ct = default)
    {
        var mattePath = MattePath(baseFileName);
        if (File.Exists(mattePath)) return mattePath;

        _status[baseFileName] = MatteStatus.Processing;
        try
        {
            var sourcePath = Path.Combine(_photo.ImagesDirectory, baseFileName);
            using var original = await Image.LoadAsync<Rgb24>(sourcePath, ct);
            int fullW = original.Width, fullH = original.Height;
            int s = _model.InputSize;

            // 1. Resize-with-pad into an s x s square (preserve aspect).
            double scale = Math.Min((double)s / fullW, (double)s / fullH);
            int rw = Math.Max(1, (int)Math.Round(fullW * scale));
            int rh = Math.Max(1, (int)Math.Round(fullH * scale));
            int padX = (s - rw) / 2, padY = (s - rh) / 2;

            using var square = new Image<Rgb24>(s, s, new Rgb24(0, 0, 0));
            using (var resized = original.Clone(c => c.Resize(rw, rh, KnownResamplers.Bicubic)))
                square.Mutate(c => c.DrawImage(resized, new Point(padX, padY), 1f));

            // 2. Inference.
            var input = new float[3 * s * s];
            _model.WriteInputTensor(square, input);
            var raw = _session.Run(input, s);

            // 3. Activation + clamp into a square float matte.
            var squareMatte = new float[s * s];
            for (int i = 0; i < raw.Length && i < squareMatte.Length; i++)
            {
                float v = _model.OutputIsLogits ? Sigmoid(raw[i]) : raw[i];
                squareMatte[i] = Math.Clamp(v, 0f, 1f);
            }

            // 4. Crop the padded region, then upscale alpha to full resolution.
            var matteFull = UpscaleAlpha(squareMatte, s, padX, padY, rw, rh, fullW, fullH);

            // 5. Optional guided-filter refine against original luminance.
            if (_matting.RefineWithGuidedFilter)
            {
                var guide = Luminance(original);
                matteFull = GuidedFilter.Apply(guide, matteFull, fullW, fullH,
                    _matting.GuidedFilterRadius, _matting.GuidedFilterEpsilon);
            }

            // 6. Save as L8 grayscale PNG.
            using var outImg = new Image<L8>(fullW, fullH);
            outImg.ProcessPixelRows(acc =>
            {
                for (int y = 0; y < fullH; y++)
                {
                    var row = acc.GetRowSpan(y);
                    for (int x = 0; x < fullW; x++)
                        row[x] = new L8((byte)Math.Clamp(matteFull[y * fullW + x] * 255f, 0f, 255f));
                }
            });
            Directory.CreateDirectory(_photo.MattesDirectory);
            await outImg.SaveAsPngAsync(mattePath, ct);

            _status[baseFileName] = MatteStatus.Ready;
            _logger.LogInformation("Computed matte for {File} ({W}x{H})", baseFileName, fullW, fullH);
            return mattePath;
        }
        catch (Exception ex)
        {
            _status[baseFileName] = MatteStatus.Failed;
            _logger.LogError(ex, "Matte computation failed for {File}", baseFileName);
            throw;
        }
    }

    private static float Sigmoid(float x) => 1f / (1f + MathF.Exp(-x));

    private static float[] Luminance(Image<Rgb24> img)
    {
        int w = img.Width, h = img.Height;
        var lum = new float[w * h];
        img.ProcessPixelRows(acc =>
        {
            for (int y = 0; y < h; y++)
            {
                var row = acc.GetRowSpan(y);
                for (int x = 0; x < w; x++)
                {
                    var p = row[x];
                    lum[y * w + x] = (0.299f * p.R + 0.587f * p.G + 0.114f * p.B) / 255f;
                }
            }
        });
        return lum;
    }

    // Bilinear sample of the unpadded square matte region, mapped to full resolution.
    private static float[] UpscaleAlpha(float[] square, int s, int padX, int padY,
        int rw, int rh, int fullW, int fullH)
    {
        var outp = new float[fullW * fullH];
        for (int y = 0; y < fullH; y++)
        {
            float sy = padY + (y + 0.5f) / fullH * rh - 0.5f;
            for (int x = 0; x < fullW; x++)
            {
                float sx = padX + (x + 0.5f) / fullW * rw - 0.5f;
                outp[y * fullW + x] = Sample(square, s, sx, sy);
            }
        }
        return outp;
    }

    private static float Sample(float[] m, int s, float fx, float fy)
    {
        int x0 = Math.Clamp((int)MathF.Floor(fx), 0, s - 1);
        int y0 = Math.Clamp((int)MathF.Floor(fy), 0, s - 1);
        int x1 = Math.Clamp(x0 + 1, 0, s - 1);
        int y1 = Math.Clamp(y0 + 1, 0, s - 1);
        float dx = Math.Clamp(fx - x0, 0f, 1f), dy = Math.Clamp(fy - y0, 0f, 1f);
        float top = m[y0 * s + x0] * (1 - dx) + m[y0 * s + x1] * dx;
        float bot = m[y1 * s + x0] * (1 - dx) + m[y1 * s + x1] * dx;
        return top * (1 - dy) + bot * dy;
    }
}
