using Photobooth.Web.Infrastructure.Matting;
namespace Photobooth.Tests.Matting;

public class GuidedFilterTests
{
    [Fact]
    public void Constant_Input_Returns_Constant()
    {
        int w = 8, h = 8;
        var guide = new float[w * h];   // all zeros
        var p = new float[w * h];
        Array.Fill(p, 0.5f);

        var outp = GuidedFilter.Apply(guide, p, w, h, radius: 2, eps: 1e-4);

        foreach (var v in outp)
            Assert.Equal(0.5f, v, 3);   // 3 decimal places tolerance
    }

    [Fact]
    public void Output_Stays_In_Unit_Range()
    {
        int w = 16, h = 16;
        var guide = new float[w * h];
        var p = new float[w * h];
        for (int i = 0; i < p.Length; i++) { guide[i] = (i % 16) / 15f; p[i] = i < p.Length / 2 ? 0f : 1f; }

        var outp = GuidedFilter.Apply(guide, p, w, h, radius: 3, eps: 1e-3);

        Assert.All(outp, v => Assert.InRange(v, -0.01f, 1.01f));
    }
}
