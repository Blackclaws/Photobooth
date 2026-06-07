using Photobooth.Web.Configuration;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Photobooth.Web.Infrastructure.Matting;

/// <summary>
/// Single matte model implementation parameterized by a descriptor.
/// Tiers differ only by data (input size, normalization, channel order), so
/// one class covers both BiRefNet-lite (High) and MODNet (Light).
/// </summary>
public sealed class OnnxMatteModel : IMatteModel
{
    private static readonly float[] ImageNetMean = { 0.485f, 0.456f, 0.406f };
    private static readonly float[] ImageNetStd  = { 0.229f, 0.224f, 0.225f };

    private readonly MatteModelDescriptor _d;
    public OnnxMatteModel(MatteModelDescriptor descriptor) => _d = descriptor;

    public int InputSize => _d.InputSize;
    public bool OutputIsLogits => _d.OutputIsLogits;

    public void WriteInputTensor(Image<Rgb24> resized, Span<float> destNchw)
    {
        int s = _d.InputSize;
        if (resized.Width != s || resized.Height != s)
            throw new ArgumentException($"Image must be {s}x{s}, was {resized.Width}x{resized.Height}.");
        if (destNchw.Length != 3 * s * s)
            throw new ArgumentException($"destNchw must be length {3 * s * s}.");

        int plane = s * s;
        // Channel index in the output planes for source R/G/B.
        // RGB: R->0,G->1,B->2 ; BGR: B->0,G->1,R->2
        int rPlane = _d.ChannelOrder == ChannelOrder.Rgb ? 0 : 2;
        int gPlane = 1;
        int bPlane = _d.ChannelOrder == ChannelOrder.Rgb ? 2 : 0;

        var pixels = new Rgb24[plane];
        resized.CopyPixelDataTo(pixels);

        for (int idx = 0; idx < plane; idx++)
        {
            var px = pixels[idx];
            destNchw[rPlane * plane + idx] = Norm(px.R, 0);
            destNchw[gPlane * plane + idx] = Norm(px.G, 1);
            destNchw[bPlane * plane + idx] = Norm(px.B, 2);
        }
    }

    private float Norm(byte value, int channel) => _d.Normalization switch
    {
        NormalizationKind.ImageNet => (value / 255f - ImageNetMean[channel]) / ImageNetStd[channel],
        NormalizationKind.Symmetric127 => (value - 127.5f) / 127.5f,
        _ => value / 255f,
    };
}
