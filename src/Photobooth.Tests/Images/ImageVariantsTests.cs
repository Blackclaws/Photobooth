using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Photobooth.Web.Configuration;
using Photobooth.Web.Infrastructure.Images;
using Photobooth.Web.Infrastructure.Storage;
namespace Photobooth.Tests.Images;

public class ImageVariantsTests
{
    [Fact]
    public void CompositeFileName_Appends_Bg_Suffix() =>
        Assert.Equal("20260608_120000__bg.jpg", ImageVariants.CompositeFileName("20260608_120000.jpg"));

    [Fact]
    public void IsComposite_Detects_Suffix()
    {
        Assert.True(ImageVariants.IsComposite("20260608_120000__bg.jpg"));
        Assert.False(ImageVariants.IsComposite("20260608_120000.jpg"));
    }

    [Fact]
    public void EffectiveFileName_Prefers_Composite_When_Present()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pb_var_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var baseFile = "20260608_120000.jpg";
            File.WriteAllText(Path.Combine(dir, baseFile), "x");
            Assert.Equal(baseFile, ImageVariants.EffectiveFileName(baseFile, dir));

            File.WriteAllText(Path.Combine(dir, ImageVariants.CompositeFileName(baseFile)), "x");
            Assert.Equal("20260608_120000__bg.jpg", ImageVariants.EffectiveFileName(baseFile, dir));
        }
        finally { Directory.Delete(dir, true); }
    }
}

public class RepositoryVariantFilterTests
{
    [Fact]
    public async Task GetAllFileNames_Excludes_Composites()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pb_repo_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "20260608_120000.jpg"), "x");
            File.WriteAllText(Path.Combine(dir, "20260608_120000__bg.jpg"), "x");
            var repo = new FileSystemImageRepository(
                Options.Create(new PhotoboothOptions { ImagesDirectory = dir }),
                NullLogger<FileSystemImageRepository>.Instance);

            var files = await repo.GetAllFileNamesAsync();

            Assert.Contains("20260608_120000.jpg", files);
            Assert.DoesNotContain("20260608_120000__bg.jpg", files);
        }
        finally { Directory.Delete(dir, true); }
    }
}
