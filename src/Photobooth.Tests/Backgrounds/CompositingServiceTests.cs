using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Photobooth.Shared;
using Photobooth.Web.Configuration;
using Photobooth.Web.Features.Backgrounds;
using Photobooth.Web.Infrastructure.Images;
using Photobooth.Web.Infrastructure.Matting;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
namespace Photobooth.Tests.Backgrounds;

public class CompositingServiceTests
{
    private const int Size = 32;

    private sealed class StubMatteService : IMatteService
    {
        private readonly string _mattesDir;
        public StubMatteService(string mattesDir) => _mattesDir = mattesDir;
        public MatteStatus GetStatus(string b) => MatteStatus.Ready;
        public Task<string> EnsureMatteAsync(string baseFileName, CancellationToken ct = default)
        {
            // Matte: left half opaque (255), right half transparent (0).
            var path = Path.Combine(_mattesDir, Path.ChangeExtension(baseFileName, ".png"));
            Directory.CreateDirectory(_mattesDir);
            using var m = new Image<L8>(Size, Size);
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                    m[x, y] = new L8((byte)(x < Size / 2 ? 255 : 0));
            m.SaveAsPng(path);
            return Task.FromResult(path);
        }
    }

    [Fact]
    public async Task ApplyAsync_Composites_Foreground_Over_Backdrop()
    {
        var root = Path.Combine(Path.GetTempPath(), "pb_comp_" + Guid.NewGuid().ToString("N"));
        var images = Path.Combine(root, "images");
        var thumbs = Path.Combine(root, "thumbs");
        var display = Path.Combine(root, "display");
        var mattes = Path.Combine(root, "matte");
        var data = Path.Combine(root, "data");
        var backgrounds = Path.Combine(root, "bg");
        foreach (var d in new[] { images, thumbs, display, mattes, data, backgrounds }) Directory.CreateDirectory(d);
        try
        {
            var baseFile = "20260608_120000.jpg";
            using (var orig = new Image<Rgb24>(Size, Size, new Rgb24(255, 0, 0))) orig.SaveAsJpeg(Path.Combine(images, baseFile));
            using (var bg = new Image<Rgb24>(Size, Size, new Rgb24(0, 0, 255))) bg.SaveAsJpeg(Path.Combine(backgrounds, "blue.jpg"));

            var photo = Options.Create(new PhotoboothOptions
            {
                ImagesDirectory = images, ThumbsDirectory = thumbs, DisplaysDirectory = display,
                MattesDirectory = mattes, DataDirectory = data, BackgroundsDirectory = backgrounds,
                ThumbnailWidth = 500, DisplayWidth = 1920,
            });
            var imageService = new ImageService(photo, new MatteQueue(), NullLogger<ImageService>.Instance);
            var catalog = new BackgroundCatalog(photo, NullLogger<BackgroundCatalog>.Instance);
            var store = new BackgroundSelectionStore(photo);
            var svc = new CompositingService(new StubMatteService(mattes), catalog, store, imageService, photo, NullLogger<CompositingService>.Instance);

            await svc.ApplyAsync(baseFile, "blue.jpg", new HarmonizationSettings { Enabled = false });

            var compositePath = Path.Combine(images, ImageVariants.CompositeFileName(baseFile));
            Assert.True(File.Exists(compositePath));
            using var result = Image.Load<Rgb24>(compositePath);
            // left region alpha=1 => original red; right region alpha=0 => backdrop blue (sample away from edge; JPEG tolerance)
            Assert.True(result[4, 16].R > 200 && result[4, 16].B < 60, $"left px was {result[4, 16]}");
            Assert.True(result[27, 16].B > 200 && result[27, 16].R < 60, $"right px was {result[27, 16]}");
            Assert.Equal("blue.jpg", store.Read(baseFile));
            Assert.True(File.Exists(Path.Combine(images, baseFile))); // original untouched
        }
        finally { Directory.Delete(root, true); }
    }

    private static (Image<Rgb24> fg, Image<L8> matte, Image<Rgb24> bg) MakeScene(Rgb24 fgColor, Rgb24 bgColor)
    {
        var fg = new Image<Rgb24>(Size, Size, fgColor);
        var bg = new Image<Rgb24>(Size, Size, bgColor);
        var matte = new Image<L8>(Size, Size);
        // Opaque subject on the left, transparent on the right, with a soft gradient
        // band in the middle (x in [10,22)) so light wrap has edge pixels to act on.
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                byte a = x < 10 ? (byte)255 : x >= 22 ? (byte)0 : (byte)(255 * (22 - x) / 12);
                matte[x, y] = new L8(a);
            }
        return (fg, matte, bg);
    }

    [Fact]
    public void Compose_ColorMatch_ShiftsSubjectTowardBackdrop()
    {
        var (fg, matte, bg) = MakeScene(new Rgb24(255, 0, 0), new Rgb24(0, 0, 255));
        try
        {
            using var plain = CompositingService.Compose(fg, matte, bg, new HarmonizationSettings { Enabled = false });
            using var matched = CompositingService.Compose(fg, matte, bg,
                new HarmonizationSettings { Enabled = true, ColorMatch = true, ColorMatchStrength = 1.0, LightWrap = false });
            // Sample interior subject pixel (left), away from edges.
            var p0 = plain[4, 16];
            var p1 = matched[4, 16];
            // Subject pulled toward blue backdrop: blue up, red down.
            Assert.True(p1.B > p0.B, $"blue {p1.B} should exceed {p0.B}");
            Assert.True(p1.R < p0.R, $"red {p1.R} should drop below {p0.R}");
        }
        finally { fg.Dispose(); matte.Dispose(); bg.Dispose(); }
    }

    [Fact]
    public void Compose_ColorMatch_ZeroStrength_EqualsPlainBlend()
    {
        var (fg, matte, bg) = MakeScene(new Rgb24(255, 0, 0), new Rgb24(0, 0, 255));
        try
        {
            using var plain = CompositingService.Compose(fg, matte, bg, new HarmonizationSettings { Enabled = false });
            using var zero = CompositingService.Compose(fg, matte, bg,
                new HarmonizationSettings { Enabled = true, ColorMatch = true, ColorMatchStrength = 0.0, LightWrap = false });
            Assert.Equal(plain[4, 16], zero[4, 16]);
            Assert.Equal(plain[27, 16], zero[27, 16]);
        }
        finally { fg.Dispose(); matte.Dispose(); bg.Dispose(); }
    }

    [Fact]
    public void Compose_LightWrap_TouchesEdgeBandOnly()
    {
        var (fg, matte, bg) = MakeScene(new Rgb24(255, 0, 0), new Rgb24(0, 0, 255));
        try
        {
            using var plain = CompositingService.Compose(fg, matte, bg, new HarmonizationSettings { Enabled = false });
            using var wrapped = CompositingService.Compose(fg, matte, bg,
                new HarmonizationSettings { Enabled = true, LightWrap = true, LightWrapStrength = 1.0, ColorMatch = false });
            // Fully-opaque interior (far left) unchanged.
            Assert.Equal(plain[2, 16], wrapped[2, 16]);
            // Fully-transparent exterior (far right) unchanged.
            Assert.Equal(plain[30, 16], wrapped[30, 16]);
            // Edge band (around x = Size/2) changed.
            bool edgeChanged = false;
            for (int x = Size / 2 - 2; x <= Size / 2 + 1; x++)
                if (!plain[x, 16].Equals(wrapped[x, 16])) edgeChanged = true;
            Assert.True(edgeChanged, "expected light wrap to alter the edge band");
        }
        finally { fg.Dispose(); matte.Dispose(); bg.Dispose(); }
    }

    [Fact]
    public async Task PreviewAsync_Returns_Downscaled_Jpeg()
    {
        var root = Path.Combine(Path.GetTempPath(), "pb_prev_" + Guid.NewGuid().ToString("N"));
        var images = Path.Combine(root, "images"); var thumbs = Path.Combine(root, "thumbs");
        var display = Path.Combine(root, "display"); var mattes = Path.Combine(root, "matte");
        var data = Path.Combine(root, "data"); var backgrounds = Path.Combine(root, "bg");
        foreach (var d in new[] { images, thumbs, display, mattes, data, backgrounds }) Directory.CreateDirectory(d);
        try
        {
            var baseFile = "20260608_120000.jpg";
            using (var orig = new Image<Rgb24>(200, 200, new Rgb24(255, 0, 0))) orig.SaveAsJpeg(Path.Combine(images, baseFile));
            using (var bg = new Image<Rgb24>(200, 200, new Rgb24(0, 0, 255))) bg.SaveAsJpeg(Path.Combine(backgrounds, "blue.jpg"));
            var photo = Options.Create(new PhotoboothOptions { ImagesDirectory = images, ThumbsDirectory = thumbs, DisplaysDirectory = display, MattesDirectory = mattes, DataDirectory = data, BackgroundsDirectory = backgrounds });
            var imageService = new ImageService(photo, new MatteQueue(), NullLogger<ImageService>.Instance);
            var svc = new CompositingService(new StubMatteService(mattes), new BackgroundCatalog(photo, NullLogger<BackgroundCatalog>.Instance), new BackgroundSelectionStore(photo), imageService, photo, NullLogger<CompositingService>.Instance);

            var bytes = await svc.PreviewAsync(baseFile, "blue.jpg", new HarmonizationSettings { Enabled = false }, maxWidth: 100);

            Assert.NotEmpty(bytes);
            using var preview = Image.Load<Rgb24>(bytes);
            Assert.True(preview.Width <= 100, $"width {preview.Width}");
            // No file written for preview.
            Assert.False(File.Exists(Path.Combine(images, ImageVariants.CompositeFileName(baseFile))));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task RemoveAsync_Deletes_Composite_And_Sidecar()
    {
        var root = Path.Combine(Path.GetTempPath(), "pb_comp_" + Guid.NewGuid().ToString("N"));
        var images = Path.Combine(root, "images"); var thumbs = Path.Combine(root, "thumbs");
        var display = Path.Combine(root, "display"); var mattes = Path.Combine(root, "matte");
        var data = Path.Combine(root, "data"); var backgrounds = Path.Combine(root, "bg");
        foreach (var d in new[] { images, thumbs, display, mattes, data, backgrounds }) Directory.CreateDirectory(d);
        try
        {
            var baseFile = "20260608_120000.jpg";
            using (var orig = new Image<Rgb24>(Size, Size, new Rgb24(255, 0, 0))) orig.SaveAsJpeg(Path.Combine(images, baseFile));
            using (var bg = new Image<Rgb24>(Size, Size, new Rgb24(0, 0, 255))) bg.SaveAsJpeg(Path.Combine(backgrounds, "blue.jpg"));
            var photo = Options.Create(new PhotoboothOptions { ImagesDirectory = images, ThumbsDirectory = thumbs, DisplaysDirectory = display, MattesDirectory = mattes, DataDirectory = data, BackgroundsDirectory = backgrounds });
            var imageService = new ImageService(photo, new MatteQueue(), NullLogger<ImageService>.Instance);
            var store = new BackgroundSelectionStore(photo);
            var svc = new CompositingService(new StubMatteService(mattes), new BackgroundCatalog(photo, NullLogger<BackgroundCatalog>.Instance), store, imageService, photo, NullLogger<CompositingService>.Instance);
            await svc.ApplyAsync(baseFile, "blue.jpg", new HarmonizationSettings { Enabled = false });

            await svc.RemoveAsync(baseFile);

            Assert.False(File.Exists(Path.Combine(images, ImageVariants.CompositeFileName(baseFile))));
            Assert.Null(store.Read(baseFile));
        }
        finally { Directory.Delete(root, true); }
    }
}
