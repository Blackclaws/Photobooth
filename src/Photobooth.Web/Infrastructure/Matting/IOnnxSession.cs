namespace Photobooth.Web.Infrastructure.Matting;
public interface IOnnxSession
{
    /// <summary>Run 1x3xSxS input, return SxS single-channel output (row-major).</summary>
    float[] Run(ReadOnlySpan<float> chwInput, int size);
}
