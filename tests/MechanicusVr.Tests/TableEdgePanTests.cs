using MechanicusVr.Core;
using MechanicusVr.Xr;
using Xunit;

public class TableEdgePanTests
{
    readonly TableEdgePan pan = new TableEdgePan();
    EdgeAim aim = new EdgeAim {
        Hand = 1, Width = 1280, Height = 720, Context = "GameContextBattleDeploy:table",
        Ready = true, Floor = true, Visible = true, Distance = .8f, Direction = Vec3.Forward,
        LocalHit = new Vec3(.1f, -.3f, 1), WorldHit = new Vec3(3, 0, 8),
        Pixel = new Vec3(510, -90, 8)
    };

    bool Start()
    {
        var rest = aim;
        rest.Direction = -Vec3.Up;
        rest.Floor = false;
        Assert.False(pan.Update(rest, 0));
        Assert.False(pan.Update(aim, .1f));
        Assert.False(pan.Update(aim, .3f));
        return pan.Update(aim, .45f);
    }

    [Fact]
    public void DeploymentRevealsOffscreenTileThroughMeasuredTopHover()
    {
        // Tuto_Battle_2 required overview hover at 206,4. Synthetic tile
        // projections model the desktop moving beneath a fixed VR table.
        Assert.True(Start());
        Assert.Equal((206, 4), (pan.X, pan.Y));
        Assert.Equal(aim.WorldHit, pan.World);
        aim.Pixel.Y = -12;
        Assert.True(pan.Update(aim, .7f));
        aim.Pixel.Y = 3;
        Assert.True(pan.Update(aim, 1f));
        aim.Pixel.Y = 60;
        Assert.False(pan.Update(aim, 1.2f));
        Assert.False(pan.Driving);
    }

    [Theory]
    [InlineData(-12, 350, 4, 360)]
    [InlineData(1320, 350, 1275, 360)]
    [InlineData(420, 725, 206, 715)]
    [InlineData(-5, -100, 206, 4)]
    public void OneEdgeAtATime(int x, int y, int expectedX, int expectedY)
    {
        aim.Pixel = new Vec3(x,y,1);
        aim.Context = "GameContextBattleControlMe:table";
        Assert.True(Start());
        Assert.Equal((expectedX, expectedY), (pan.X,pan.Y));
    }

    [Theory]
    [InlineData("GameContextBattleDeploy GameContextDungeonTutorial:table")]
    [InlineData("GameContextBattleControlMe GameContextDialog:table")]
    [InlineData("GameContextBattleControlMe:panel")]
    [InlineData("GameContextBattleConfirmMove:table")]
    [InlineData("GameContextBattleControlSkill:table")]
    [InlineData("GameContextBattleControlEnemy:table")]
    [InlineData("GameContextBattleDeployExtra:table")]
    [InlineData(null)]
    public void OnlyUnobstructedPlayerAndDeploymentContexts(string context)
    {
        aim.Context = context;
        Assert.False(Start());
    }

    [Fact]
    public void NoIdleActivationEvenAcrossAProjectionChange()
    {
        for (int i=0; i<100; i++)
        {
            aim.Direction.X = i%2 * .005f;
            aim.Pixel.Y = i < 10 ? 200 : -60;
            Assert.False(pan.Update(aim,i*.1f));
        }
    }

    [Theory]
    [InlineData("up")]
    [InlineData("down")]
    [InlineData("behind")]
    [InlineData("too far")]
    [InlineData("behind camera")]
    [InlineData("in frame")]
    [InlineData("off headset")]
    [InlineData("no ground")]
    [InlineData("nan")]
    public void RejectStrayHits(string why)
    {
        switch (why)
        {
            case "up": aim.Direction.Y = 2; break;
            case "down": aim.Direction.Y = -5; break;
            case "behind": aim.Direction.Z = -1; break;
            case "too far": aim.Distance = 10; break;
            case "behind camera": aim.Pixel.Z = -1; break;
            case "in frame": aim.Pixel.Y = 0; break;
            case "off headset": aim.Visible = false; break;
            case "no ground": aim.Floor = false; break;
            case "nan": aim.Pixel.X = float.NaN; break;
        }
        Assert.False(Start());
        Assert.False(pan.Update(aim,.8f));
    }

    [Theory]
    [InlineData("controls")]
    [InlineData("context")]
    [InlineData("other hand")]
    [InlineData("drift")]
    [InlineData("resize")]
    [InlineData("view")]
    [InlineData("frame gap")]
    public void InterruptedPanNeverResumesFromAStalePose(string why)
    {
        Assert.True(Start());
        var interrupted = aim;
        switch (why)
        {
            case "controls": interrupted.Ready = false; break;
            case "context": interrupted.Context = "GameContextBattleControlMe:table"; break;
            case "other hand": interrupted.Hand = 0; break;
            case "drift": interrupted.LocalHit.X += .2f; break;
            case "resize": interrupted.Width = 1920; break;
            case "view": interrupted.Visible = false; break;
        }
        Assert.False(pan.Update(interrupted,why == "frame gap" ? 1 : .5f));
        for (int i=0; i<15; i++) Assert.False(pan.Update(aim,1.1f + i*.1f));
    }

    [Fact]
    public void ControlsAndStickBlockOnEitherHand()
    {
        var owner = new HandSample { Active = true, AimValid = true };
        Assert.False(TableEdgePan.Available(default,owner,.65f,.2f));
        Assert.False(TableEdgePan.Available(new HandSample { Active = true },owner,.65f,.2f));
        Assert.True(TableEdgePan.Available(owner,default,.65f,.2f));
        foreach (var control in new [] { new HandSample { Select=1 }, new HandSample { Squeeze=1 },
            new HandSample { StickClick=1 }, new HandSample { Back=1 }, new HandSample { Confirm=1 },
            new HandSample { StickY=-1 }, new HandSample { StickX=.15f, StickY=.15f } })
        {
            var busy = control;
            busy.Active = busy.AimValid = true;
            Assert.False(TableEdgePan.Available(owner,busy,.65f,.2f));
            Assert.False(TableEdgePan.Available(busy,owner,.65f,.2f));
        }
    }

    [Fact]
    public void StationaryOrWrongWayCameraStopsAndNeedsNewAim()
    {
        Assert.True(Start());
        Assert.True(pan.Update(aim,.7f));
        aim.Pixel.Y -= 10;
        Assert.False(pan.Update(aim,1f));
        Assert.Equal("stalled",pan.Stop);
        for (int i=0; i<20; i++) Assert.False(pan.Update(aim,1.1f+i*.1f));
        aim.Direction.X += .2f;
        Assert.False(pan.Update(aim,3.2f));
        Assert.True(pan.Update(aim,3.6f));
    }

    [Fact]
    public void LimitsEvenContinuousProgressAndUsesLiveInset()
    {
        pan.Limit = .65f;
        pan.Inset = 6;
        Assert.True(Start());
        Assert.Equal(6,pan.Y);
        aim.Pixel.Y += 10;
        Assert.True(pan.Update(aim,.85f));
        aim.Pixel.Y += 10;
        Assert.False(pan.Update(aim,1.2f));
        Assert.Equal("limit",pan.Stop);
    }

    [Fact]
    public void EyeProjectionRequiresPositiveDepthAndViewport()
    {
        Assert.True(TableEdgePan.InEye(new Vec3(.2f,.3f,2)));
        Assert.False(TableEdgePan.InEye(new Vec3(-.01f,.3f,2)));
        Assert.False(TableEdgePan.InEye(new Vec3(.2f,1,2)));
        Assert.False(TableEdgePan.InEye(new Vec3(.2f,.3f,-1)));
    }

    [Fact]
    public void AStallJustInsideTheClientCannotRestartViaOrdinaryHover()
    {
        Assert.True(pan.AllowFloorHover(206,4,1280,720));
        Assert.True(Start());
        aim.Pixel.Y = 4;
        Assert.True(pan.Update(aim,.7f));
        Assert.True(pan.Update(aim,1f));
        Assert.False(pan.Update(aim,1.3f));
        Assert.False(pan.AllowFloorHover(510,4,1280,720));
        Assert.True(pan.AllowFloorHover(510,80,1280,720));
        Assert.True(pan.AllowFloorHover(510,4,1280,720));
    }

    [Fact]
    public void SlowIdleDriftCannotArmAPan()
    {
        for (int i=0; i<30; i++)
        {
            aim.Direction.X = .005f*i;
            Assert.False(pan.Update(aim,.2f*i));
        }
    }

    [Theory]
    [InlineData("panel 640 200",false)]
    [InlineData("world 640 800",true)]
    public void VirtualPanelAimCannotDriveThroughTransparentHud(string command, bool expected)
    {
        var script = new VirtualHandScript(_ => { });
        var hands = new HandSample[2];
        using var input = new System.IO.MemoryStream(System.Text.Encoding.UTF8.GetBytes(command + "\n"));
        script.Read(input);
        bool Tick(float now)
        {
            aim.Hud = false;
            script.Tick(now,hands,(world,x,y) =>
            {
                // Same pose in both cases, panel resolver marks only this frame.
                aim.Hud = !world;
                return aim.LocalHit;
            });
            aim.Direction = hands[1].AimRotation * Vec3.Forward;
            aim.Ready = TableEdgePan.Available(hands[1], hands[0], .65f, .2f);
            return pan.Update(aim,now);
        }
        Assert.False(Tick(0));
        Assert.False(Tick(.1f));
        Assert.False(Tick(.2f));
        Assert.Equal(expected,Tick(.6f));
    }
}
