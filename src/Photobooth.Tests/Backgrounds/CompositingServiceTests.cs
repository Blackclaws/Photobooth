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
