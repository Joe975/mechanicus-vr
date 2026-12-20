using MechanicusVr.Core;
using Xunit;

public class BeforeUiFrameTests
{
    [Theory]
    [InlineData(21,21,true)]
    [InlineData(20,21,false)]
    [InlineData(21,22,false)]
    public void OnlyTheFirstSameFrameUiAfterWorldCanRead(int world, int ui, bool accept)
    {
        var f = new BeforeUiFrame(21);
        f.World(world);
        Assert.Equal(accept, f.FirstUi(ui));
        f.World(21);
        Assert.False(f.FirstUi(21));
        Assert.True(f.Matches(21));
        Assert.False(f.Matches(22));
    }
}
