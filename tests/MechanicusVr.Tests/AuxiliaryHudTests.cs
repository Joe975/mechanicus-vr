using MechanicusVr.Core;
using Xunit;

public class AuxiliaryHudTests
{
    const string Play = "GameContextBattleControlMe";

    static AuxiliaryHud Frame(int build = GameBuild.Steam14431362, string scene = "Ekropis_B_01",
        string context = Play, int cameras = 6, int layer = 5, int depth = 50, int mask = 1<<26,
        bool signature = true, int second = 3, int firstDepth = 10, int firstMask = 32, int buffers = 0)
    {
        var stack = new AnchorCameraSet();
        stack.Label(layer);
        stack.Camera(firstMask);
        stack.Camera(mask);
        stack.Camera(1<<26);
        var f = new AuxiliaryHud(build,scene,context,cameras,stack);
        f.Camera(1,firstMask,firstDepth,true,0);
        f.Camera(2,mask,depth,signature,buffers);
        f.Camera(second,1<<26,50,true,0);
        return f;
    }

    static AuxiliaryHud Roots(AuxiliaryHud f, int battle = 1, int loading = 3, int tutorial = 2,
        int loadingCount = 0, int tutorialCount = 0)
    {
        f.Root(AuxiliaryRoot.Tutorial,tutorial,tutorialCount);
        f.Root(AuxiliaryRoot.Battle,battle,100);
        f.Root(AuxiliaryRoot.Loading,loading,loadingCount);
        return f;
    }

    [Fact]
    public void OnlyExplicitOptInChangesTheMainPass()
    {
        foreach (var f in new[] { Roots(Frame()), Roots(Frame(scene:"Ekropis_B_10",context:"GameContextBattleDeploy")),
            Roots(Frame(context:Play+" GameContextBattleConfirmMove"),loading:2,tutorial:3) })
        {
            Assert.Equal(AuxiliaryReason.Empty,f.Reason);
            Assert.True(f.Skip("SkipEmpty",0));
            Assert.False(f.Skip("Audit",0));
            Assert.False(f.Skip("Off",0));
            Assert.False(f.Skip("skipempty",0));
            Assert.False(f.Skip(null,0));
            Assert.False(f.Skip("SkipEmpty",1));
            Assert.False(f.Skip("SkipEmpty",2));
        }
    }

    [Fact]
    public void OneActiveRendererOnEitherRootRetainsBothCamerasImmediately()
    {
        Assert.True(Roots(Frame()).Skip("SkipEmpty",0));
        Assert.Equal(AuxiliaryReason.Graphics,Roots(Frame(),tutorialCount:1).Reason);
        Assert.False(Roots(Frame(),loadingCount:1).Skip("SkipEmpty",0));
        Assert.False(Frame().Skip("SkipEmpty",0));
        Assert.False(default(AuxiliaryHud).Skip("SkipEmpty",0));
        Assert.True(Roots(Frame()).Skip("SkipEmpty",0));
    }

    [Fact]
    public void RejectDriftEvenIfLayerIntersectionWouldMatch()
    {
        foreach (var f in new[] { Frame(build:0), Frame(scene:"Ekropis_B_02"), Frame(context:Play+" GameContextSettings"),
            Frame(cameras:7), Frame(cameras:5), Frame(layer:26), Frame(depth:51), Frame(mask:(1<<26)|1),
            Frame(signature:false), Frame(firstDepth:9), Frame(firstMask:33), Frame(second:2) })
            Assert.False(Roots(f).Skip("SkipEmpty",0));

        Assert.Equal(AuxiliaryReason.Commands,Roots(Frame(buffers:1)).Reason);
        var extra = Roots(Frame());
        extra.Camera(4,1<<26,50,true,0);
        Assert.False(extra.Skip("SkipEmpty",0));
    }

    [Fact]
    public void CallbackInvalidationWithdrawsPermissionForThisFrame()
    {
        var f = Roots(Frame());
        Assert.True(f.Skip("SkipEmpty",0));
        f.Reject(AuxiliaryReason.Changed);
        Assert.False(f.Skip("SkipEmpty",0));
        Assert.Equal(AuxiliaryReason.Changed,f.Reason);
    }

    [Fact]
    public void RequireUniqueRolesAndActualCameraReferences()
    {
        Assert.False(Roots(Frame(),battle:2, tutorial:1).Skip("SkipEmpty",0));
        Assert.False(Roots(Frame(),loading:2).Skip("SkipEmpty",0));
        Assert.False(Roots(Frame(),tutorial:4).Skip("SkipEmpty",0));
        var duplicate = Roots(Frame());
        duplicate.Root(AuxiliaryRoot.Loading,3,0);
        Assert.False(duplicate.Skip("SkipEmpty",0));
        var world = Roots(Frame());
        world.Reject(AuxiliaryReason.Canvas);
        Assert.False(world.Skip("SkipEmpty",0));
    }
}
