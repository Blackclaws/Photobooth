using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
namespace Photobooth.Web.Infrastructure.Matting;

public interface IMatteModel
{
    int InputSize { get; }
    bool OutputIsLogits { get; }
    /// <summary>Fill an NCHW float buffer (length 3*InputSize*InputSize) from an already-resized image.</summary>
    void WriteInputTensor(Image<Rgb24> resized, Span<float> destNchw);
}
