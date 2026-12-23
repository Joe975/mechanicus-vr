using MechanicusVr.Core;
using System.Collections.Generic;
using Xunit;

public class PanelTabTests
{
    [Fact]
    public void NoosphereTabLeavesTheBattlePauseGearAndObjectivesClear()
    {
        // 1280x720 bridge battle. Pause centre (1256,58), Noosphere crop
        // 1228..1280 x 76..137, objectives begin on row 138.
        var hud = new Surface(new Vec3(0,0,1),Quat.Identity,1.04f,1280,720);
        var pose = new PanelPose(hud.At(1254f/1280,1-106.5f/720),hud.Rotation);
        var button = new HudQuad(1,1228,76,1280,137,PanelPart.Noosphere,
            1254,106.5f,pose,hud.Width/hud.W,new List<HudQuad>(),8);
        var tab = button.Tab(.085f);
        bool Hits(int x,int y) => tab.Hit(Vec3.Zero,hud.Pixel(x,y).Normalized,out _,out _,out _);
        Assert.False(Hits(1256,58));
        Assert.False(Hits(1256,106));
        Assert.False(Hits(1176,138));
        Assert.True(Hits(1176,106));
    }
}
