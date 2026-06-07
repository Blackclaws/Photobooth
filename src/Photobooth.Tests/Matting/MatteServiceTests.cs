using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Photobooth.Web.Configuration;
using Photobooth.Web.Infrastructure.Matting;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
namespace Photobooth.Tests.Matting;

public class MatteServiceTests
{
    private sealed class FakeSession : IOnnxSession
    {
        // Returns left half = 1.0 (foreground), right half = 0.0 (background).
        public float[] Run(ReadOnlySpan<float> chwInput, int size)
        {
            var m = new float[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    m[y * size + x] = x < size / 2 ? 1f : 0f;
            return m;
        }
    }

    private static (MatteService svc, string dir, string baseFile) Build()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pb_matte_" + Guid.NewGuid().ToString("N"));
        var images = Path.Combine(dir, "images");
        var mattes = Path.Combine(dir, "matte");
        Directory.CreateDirectory(images);
        Directory.CreateDirectory(mattes);

        var baseFile = "20260608_120000.jpg";
        using (var src = new Image<Rgb24>(64, 40, new Rgb24(120, 120, 120)))
            src.SaveAsJpeg(Path.Combine(images, baseFile));

        var photoOpts = Options.Create(new PhotoboothOptions { ImagesDirectory = images, MattesDirectory = mattes });
        var matteOpts = Options.Create(new MattingOptions { Tier = MattingTier.Light, RefineWithGuidedFilter = false });
        var model = new OnnxMatteModel(matteOpts.Value.Active);
        var svc = new MatteService(new FakeSession(), model, photoOpts, matteOpts, NullLogger<MatteService>.Instance);
        return (svc, dir, baseFile);
    }

    [Fact]
    public async Task EnsureMatteAsync_Writes_Full_Resolution_L8_Matte()
    {
        var (svc, dir, baseFile) = Build();
        try
        {
            var path = await svc.EnsureMatteAsync(baseFile);
            Assert.True(File.Exists(path));
            using var matte = Image.Load<L8>(path);
            Assert.Equal(64, matte.Width);   // upscaled back to original
            Assert.Equal(40, matte.Height);
            // left side ~ opaque (255), right side ~ transparent (0)
            Assert.True(matte[4, 20].PackedValue > 200);
            Assert.True(matte[60, 20].PackedValue < 55);
            Assert.Equal(MatteStatus.Ready, svc.GetStatus(baseFile));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task EnsureMatteAsync_Is_Idempotent_When_Cached()
    {
        var (svc, dir, baseFile) = Build();
        try
        {
            var p1 = await svc.EnsureMatteAsync(baseFile);
            var firstWrite = File.GetLastWriteTimeUtc(p1);
            var p2 = await svc.EnsureMatteAsync(baseFile);
            Assert.Equal(p1, p2);
            Assert.Equal(firstWrite, File.GetLastWriteTimeUtc(p2)); // not rewritten
        }
        finally { Directory.Delete(dir, true); }
    }
}
