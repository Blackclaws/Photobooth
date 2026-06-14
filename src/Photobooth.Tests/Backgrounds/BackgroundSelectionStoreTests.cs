using Microsoft.Extensions.Options;
using Photobooth.Shared;
using Photobooth.Web.Configuration;
using Photobooth.Web.Features.Backgrounds;

namespace Photobooth.Tests.Backgrounds;

public class BackgroundSelectionStoreTests
{
    private static BackgroundSelectionStore NewStore(out string dataDir)
    {
        dataDir = Path.Combine(Path.GetTempPath(), "pb_store_" + Guid.NewGuid().ToString("N"));
        return new BackgroundSelectionStore(Options.Create(new PhotoboothOptions { DataDirectory = dataDir }));
    }

    [Fact]
    public void Save_And_ReadSettings_RoundTrips()
    {
        var store = NewStore(out var dir);
        try
        {
            var settings = new HarmonizationSettings { Enabled = true, LightWrap = false, LightWrapStrength = 0.3, ColorMatch = true, ColorMatchStrength = 0.8 };
            store.Save("img.jpg", "bg1", settings);

            Assert.Equal("bg1", store.Read("img.jpg"));
            var read = store.ReadSettings("img.jpg");
            Assert.NotNull(read);
            Assert.False(read!.LightWrap);
            Assert.Equal(0.8, read.ColorMatchStrength);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public void ReadSettings_LegacySidecar_ReturnsNull_NoThrow()
    {
        var store = NewStore(out var dir);
        try
        {
            var sidecarDir = Path.Combine(dir, "backgrounds");
            Directory.CreateDirectory(sidecarDir);
            File.WriteAllText(Path.Combine(sidecarDir, "img.json"), "{\"BackgroundId\":\"bg1\"}");

            Assert.Equal("bg1", store.Read("img.jpg"));
            Assert.Null(store.ReadSettings("img.jpg"));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}
