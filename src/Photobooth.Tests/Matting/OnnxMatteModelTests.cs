using Photobooth.Web.Configuration;
using Photobooth.Web.Infrastructure.Matting;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
namespace Photobooth.Tests.Matting;

public class OnnxMatteModelTests
{
    private static Image<Rgb24> TwoByTwo()
    {
        // pixels: (255,0,0) (0,255,0) / (0,0,255) (255,255,255)
        var img = new Image<Rgb24>(2, 2);
        img[0, 0] = new Rgb24(255, 0, 0);
        img[1, 0] = new Rgb24(0, 255, 0);
        img[0, 1] = new Rgb24(0, 0, 255);
        img[1, 1] = new Rgb24(255, 255, 255);
        return img;
    }

    [Fact]
    public void Rgb_ImageNet_Normalization_And_Layout()
    {
        var d = new MatteModelDescriptor
        {
            ModelFileName = "x", DownloadUrl = "x", Sha256 = "", InputSize = 2,
            Normalization = NormalizationKind.ImageNet, ChannelOrder = ChannelOrder.Rgb,
        };
        var model = new OnnxMatteModel(d);
        var buf = new float[3 * 2 * 2];
        using var img = TwoByTwo();
        model.WriteInputTensor(img, buf);

        // NCHW: plane R at [0..3], pixel (0,0) red R=255 => (1-0.485)/0.229
        Assert.Equal((1f - 0.485f) / 0.229f, buf[0], 3);
        // plane G at offset 4, pixel (0,0) red G=0 => (0-0.456)/0.224
        Assert.Equal((0f - 0.456f) / 0.224f, buf[4], 3);
        // plane B at offset 8, pixel (1,1) white B=255 => (1-0.406)/0.225 at index 8+3
        Assert.Equal((1f - 0.406f) / 0.225f, buf[8 + 3], 3);
    }

    [Fact]
    public void Bgr_Symmetric_Normalization_Swaps_Channels()
    {
        var d = new MatteModelDescriptor
        {
            ModelFileName = "x", DownloadUrl = "x", Sha256 = "", InputSize = 2,
            Normalization = NormalizationKind.Symmetric127, ChannelOrder = ChannelOrder.Bgr,
        };
        var model = new OnnxMatteModel(d);
        var buf = new float[3 * 2 * 2];
        using var img = TwoByTwo();
        model.WriteInputTensor(img, buf);

        // BGR: plane0 = Blue. pixel (0,0) red => B=0 => (0-127.5)/127.5 = -1
        Assert.Equal(-1f, buf[0], 3);
        // plane2 = Red. pixel (0,0) red => R=255 => (255-127.5)/127.5 = 1
        Assert.Equal(1f, buf[8], 3);
    }
}
