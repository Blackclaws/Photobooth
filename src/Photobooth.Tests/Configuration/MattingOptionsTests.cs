using Photobooth.Web.Configuration;
namespace Photobooth.Tests.Configuration;

public class MattingOptionsTests
{
    [Fact]
    public void Active_Tier_High_Returns_High_Descriptor()
    {
        var o = new MattingOptions { Tier = MattingTier.High };
        Assert.Equal(o.High, o.Active);
        Assert.Equal(1024, o.InferenceSize);
    }

    [Fact]
    public void Active_Tier_Light_Returns_Light_Descriptor()
    {
        var o = new MattingOptions { Tier = MattingTier.Light };
        Assert.Equal(o.Light, o.Active);
        Assert.Equal(512, o.InferenceSize);
        Assert.Equal(ChannelOrder.Bgr, o.Active.ChannelOrder);
    }

    [Fact]
    public void InferenceResolutionOverride_Wins()
    {
        var o = new MattingOptions { Tier = MattingTier.High, InferenceResolutionOverride = 768 };
        Assert.Equal(768, o.InferenceSize);
    }
}
