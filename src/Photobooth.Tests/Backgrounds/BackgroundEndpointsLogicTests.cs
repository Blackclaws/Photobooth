using Photobooth.Web.Infrastructure.Images;
namespace Photobooth.Tests.Backgrounds;

public class BackgroundEndpointsLogicTests
{
    [Fact]
    public void Effective_File_Used_For_Share_And_Print()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pb_eff_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var baseFile = "20260608_120000.jpg";
            File.WriteAllText(Path.Combine(dir, baseFile), "x");
            Assert.Equal(baseFile, ImageVariants.EffectiveFileName(baseFile, dir));
            File.WriteAllText(Path.Combine(dir, ImageVariants.CompositeFileName(baseFile)), "x");
            Assert.Equal(ImageVariants.CompositeFileName(baseFile), ImageVariants.EffectiveFileName(baseFile, dir));
        }
        finally { Directory.Delete(dir, true); }
    }
}
