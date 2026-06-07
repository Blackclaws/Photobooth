using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Photobooth.Web.Configuration;
using Photobooth.Web.Features.Backgrounds;
namespace Photobooth.Tests.Backgrounds;

public class BackgroundCatalogTests
{
    private static (string dir, BackgroundCatalog cat) Build()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pb_bg_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var opts = Options.Create(new PhotoboothOptions { BackgroundsDirectory = dir });
        return (dir, new BackgroundCatalog(opts, NullLogger<BackgroundCatalog>.Instance));
    }

    [Fact]
    public void List_Returns_Image_Files_With_Urls()
    {
        var (dir, cat) = Build();
        try
        {
            File.WriteAllText(Path.Combine(dir, "beach.jpg"), "x");
            File.WriteAllText(Path.Combine(dir, "notes.txt"), "x"); // ignored
            var list = cat.List();
            Assert.Single(list);
            Assert.Equal("beach.jpg", list[0].Id);
            Assert.Equal("/api/backgrounds/beach.jpg/thumb", list[0].ThumbnailUrl);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void ResolveFullPath_Rejects_Traversal()
    {
        var (dir, cat) = Build();
        try { Assert.Null(cat.ResolveFullPath("../secret.jpg")); }
        finally { Directory.Delete(dir, true); }
    }
}
