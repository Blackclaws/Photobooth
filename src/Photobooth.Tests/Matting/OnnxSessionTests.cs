using Photobooth.Web.Infrastructure.Matting;
namespace Photobooth.Tests.Matting;

public class OnnxSessionTests
{
    // Set PHOTOBOOTH_TEST_MODEL to an absolute .onnx path to run this locally.
    private static string? ModelPath => Environment.GetEnvironmentVariable("PHOTOBOOTH_TEST_MODEL");

    [SkippableFact]
    public void Run_Produces_Matte_Sized_Output()
    {
        Skip.If(string.IsNullOrEmpty(ModelPath) || !File.Exists(ModelPath),
            "Set PHOTOBOOTH_TEST_MODEL to a staged .onnx to run.");

        int size = 512;
        using var session = new OnnxSession(ModelPath!);
        var input = new float[3 * size * size]; // zeros
        var outp = session.Run(input, size);
        Assert.Equal(size * size, outp.Length);
    }
}
