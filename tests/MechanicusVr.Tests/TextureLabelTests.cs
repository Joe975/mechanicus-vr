using MechanicusVr.Core;
using Xunit;

public class TextureLabelTests
{
    [Theory]
    [InlineData("TempBuffer 15768 1280x720", "TempBuffer")]
    [InlineData("TempBuffer 3 1280x720", "TempBuffer")]
    [InlineData("TempBuffer X", "TempBuffer X")]
    [InlineData("Shadowmap", "Shadowmap")]
    public void NumberedTargetsAggregateWithoutHidingFormatOrBacking(string source, string label)
    {
        Assert.Equal(label+" 1280x720 RGFloat idle",TextureLabel.Of(source,1280,720,"RGFloat",false));
        Assert.Equal(label+" 2468x2740 ARGB32 created",TextureLabel.Of(source,2468,2740,"ARGB32",true));
    }
}
