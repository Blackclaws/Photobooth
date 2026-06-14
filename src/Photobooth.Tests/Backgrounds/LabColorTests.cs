using Photobooth.Web.Features.Backgrounds;
using SixLabors.ImageSharp.PixelFormats;

namespace Photobooth.Tests.Backgrounds;

public class LabColorTests
{
    [Theory]
    [InlineData(255, 0, 0)]
    [InlineData(0, 255, 0)]
    [InlineData(0, 0, 255)]
    [InlineData(128, 64, 200)]
    [InlineData(0, 0, 0)]
    [InlineData(255, 255, 255)]
    public void RgbToLab_RoundTrips_WithinTolerance(byte r, byte g, byte b)
    {
        var (L, a, bb) = LabColor.RgbToLab(new Rgb24(r, g, b));
        var back = LabColor.LabToRgb(L, a, bb);
        Assert.True(Math.Abs(back.R - r) <= 2, $"R {back.R} vs {r}");
        Assert.True(Math.Abs(back.G - g) <= 2, $"G {back.G} vs {g}");
        Assert.True(Math.Abs(back.B - b) <= 2, $"B {back.B} vs {b}");
    }
}
