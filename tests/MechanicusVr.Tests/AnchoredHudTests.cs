using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using MechanicusVr.Core;
using MechanicusVr.Xr;
using Xunit;

public class AnchoredHudTests
{
    static readonly Surface Panel = new Surface(new Vec3(0, -.2f, .66f), Quat.Identity, 1.04f, 1280, 720);

    // The native button stays at the same desktop pixel while a grip moves the table.
    static HudQuad Label(Vec3 anchor) =>
        new HudQuad(1, 770, 220, 837, 284, 805.5f, 243.5f, anchor, Vec3.Zero,
            Panel.Width/Panel.W, 0, new List<HudQuad>(), 1);

    static Vec3 Button(Vec3 anchor) => Label(anchor).Pixel(805,243);

    [Fact]
    public void ContrastUsesOnlyTheEnemyWarningCropAndKeepsNativePixels()
    {
        var q = Label(new Vec3(.2f,-.15f,.9f));
        var warning = new HudWarning(q, 776, 222, 821, 244);
        const string move = "GameContextBattleControlMe GameContextBattleConfirmMove";
        const string enemy = "Necron Entity UI(Clone)";
        Assert.True(HudWarning.Enabled(move, enemy, .7f));
        Assert.False(HudWarning.Enabled(move, enemy, 0));
        Assert.False(HudWarning.Enabled(move, enemy, float.NaN));
        Assert.False(HudWarning.Enabled(move, enemy, 1.01f));
        Assert.False(HudWarning.Enabled("GameContextBattleControlMe", enemy, 1));
        Assert.False(HudWarning.Enabled(move, "HUDMoveValidation(Clone)", 1));
        Assert.True(warning.Valid);
        Assert.False(new HudWarning(q,769,222,821,244).Valid);
        Assert.False(new HudWarning(q,776,222,821,285).Valid);
        Assert.False(new HudWarning(q,821,222,821,244).Valid);
        Assert.False(default(HudWarning).Valid);
        Near.Eq(q.Face.At(0,0), q.Edge(q.X, q.Bottom));
        Near.Eq(q.Face.At(1,1), q.Edge(q.Right, q.Y));
        Near.Eq(q.Pixel(793,232), (q.Edge(793,232)+q.Edge(794,233))*.5f);
    }

    [Theory]
    [InlineData("HUDMoveValidation(Clone)",true)]
    [InlineData("HUDMoveOpportunity(Clone)",true)]
    [InlineData("HUDMoveValidation",false)]
    [InlineData("Necron Entity UI(Clone)",false)]
    [InlineData("Techpriest UI(Clone)",false)]
    [InlineData(null,false)]
    public void LiftOnlyTheMovePairAndKeepItsRayTarget(string root, bool move)
    {
        float extra = HudQuad.MoveOffset(root,.034f);
        Assert.Equal(move ? .034f : 0f, extra);
        Assert.Equal(0,HudQuad.MoveOffset(root,0));
        var tile = new Vec3(.067f,-.478f,.639f);
        var q = new HudQuad(1,662,378,682,398,672,388,tile,Vec3.Zero,
            .00105f,extra,new List<HudQuad>(),1);
        if (move) Assert.True(q.Face.Center.Y > -.452f);
        else Near.Eq(tile,q.Face.Center);
        foreach (float x in new[]{-.22f,.22f})
        {
            var origin = new Vec3(x,-.24f,.32f);
            Assert.True(q.Hit(origin,(q.Pixel(671,387)-origin).Normalized,out int px,out int py,out _));
            Assert.Equal((671,387),(px,py));
        }
    }

    [Fact]
    public void ButtonFollowsTheUnitInsteadOfStayingOnTheDesktopPlane()
    {
        var anchor = new Vec3(.1f, -.32f, .85f);
        var drag = new Vec3(.22f, -.1f, .15f);
        Near.Eq(drag, Button(anchor + drag) - Button(anchor));
    }

    [Theory]
    [InlineData(0,770,220)]
    [InlineData(1,836,283)]
    [InlineData(0,805,243)]
    [InlineData(1,805,243)]
    public void VirtualPanelCommandAimsThroughTrackedPoseAndHitsNativePixel(int h, int x, int y)
    {
        var script = new VirtualHandScript(_ => {}) { AimSeconds = 0 };
        var hands = new HandSample[2];
        var anchor = new Vec3(.28f, -.29f, .85f);
        HudQuad q = Label(anchor);
        using var file = new MemoryStream(Encoding.ASCII.GetBytes($"{(h == 0 ? "L" : "R")} panel {x} {y} click\n"));
        script.Read(file);
        Vec3 Aim(bool world, int px, int py)
        {
            Assert.False(world);
            Assert.True(q.Contains(px,py));
            return q.Pixel(px,py);
        }
        script.Tick(0,hands,Aim);
        script.Tick(.1f,hands,Aim);
        q = Label(anchor - Vec3.Right * .1f);
        script.Tick(.2f,hands,Aim);
        var hand = hands[h];
        Assert.Equal(1f, hand.Select);
        Assert.True(q.Hit(hand.AimPosition,hand.AimRotation * Vec3.Forward,out int px,out int py,out var spot));
        Assert.Equal((x,y),(px,py));
        Near.Eq(q.Pixel(x,y),spot);
        Assert.False(q.Contains(q.Right,y));
        Assert.False(q.Contains(x,q.Bottom));
        Assert.False(q.Hit(hand.AimPosition,(Panel.Pixel(x,y)-hand.AimPosition).Normalized,out _,out _,out _));
    }

    [Fact]
    public void OffsetAndLiftUseDesktopAxesAndFlipOnlyAffectsSampling()
    {
        var q = new HudQuad(1,40,50,160,150,90.5f,110.5f,Vec3.Forward,Vec3.Zero,.002f,.03f,
            new List<HudQuad>(),1);
        Near.Eq(new Vec3(.02f,.05f,1),q.Pixel(100,100));
        Near.Eq(.75f,q.V(q.Y,200,false));
        Near.Eq(.25f,q.V(q.Y,200,true));
        Near.Eq(.25f,q.V(q.Bottom,200,false));
        Near.Eq(.75f,q.V(q.Bottom,200,true));
        Assert.False(q.Hit(Vec3.Zero,-Vec3.Forward,out _,out _,out _));
    }

    [Fact]
    public void BothEyeProjectionsAgreeWithUnitDuringInclineTravelAndHeadMovement()
    {
        var rig = new SeatedTable();
        var pivot = new Vec3(80,5,25);
        var head = new Vec3(.3f,.5f,-.6f);
        var rotation = Quat.AxisAngle(Vec3.Up,.3f);
        var hands = new[] { new HandSample { Active = true, GripValid = true }, default };
        rig.Settings.InclineDegrees = 20;
        rig.Update(1,Vec3.Zero,Quat.Identity,pivot,20,head,rotation,hands,true,false,0);
        hands[0].StickX = 1;
        head += new Vec3(.05f,0,.03f);
        rig.Update(1,Vec3.Zero,Quat.Identity,pivot,20,head,rotation,hands,true,false,.04f);
        var world = pivot + new Vec3(-1,2,.5f);
        var label = new HudQuad(7,0,0,80,40,40,20,rig.ToLocal(world),head,.001f,0,new List<HudQuad>(),1);
        var projected = new List<float>();
        foreach (float offset in new[] { -.033f, .033f })
        {
            Vec3 eye = head + rotation * Vec3.Right * offset;
            var projection = StereoMath.Projection(new EyeFov(-1,.85f,.95f,-1),.01f,100f);
            var local = projection * StereoMath.WorldToCamera(eye, rotation);
            var game = projection * StereoMath.WorldToCamera(rig.ToWorld(eye),rig.ToWorldRotation(rotation));
            var actual = local.MultiplyPoint(label.Face.Center);
            var expected = game.MultiplyPoint(world);
            Near.Eq(expected.X,actual.X);
            Near.Eq(expected.Y,actual.Y);
            projected.Add(actual.X);
        }
        Assert.True(projected[0] > projected[1]);
    }

    [Fact]
    public void OverlapRequiresSeparatePassAndExceedingLimitAborts()
    {
        var labels = new List<HudQuad>();
        HudQuad Add(int x)
        {
            var q = new HudQuad(labels.Count+1,x,20,x+50,60,x,20,Vec3.Forward,Vec3.Zero,.001f,0,labels,2);
            labels.Add(q);
            return q;
        }
        Assert.Equal(1,Add(4).Batch);
        Assert.Equal(1,Add(100).Batch);
        Assert.Equal(2,Add(30).Batch);
        Assert.Throws<InvalidOperationException>(() => Add(16));
    }

    [Fact]
    public void PinOptInAndViewAreAllRequired()
    {
        int build = GameBuild.Steam14431362;
        Assert.True(HudIsolation.Allowed(build,true,true,true));
        Assert.False(HudIsolation.Allowed(build,false,true,true));
        Assert.False(HudIsolation.Allowed(build,true,false,true));
        Assert.False(HudIsolation.Allowed(build,true,true,false));
        Assert.False(HudIsolation.Allowed(GameBuild.Unknown,true,true,true));
    }

    sealed class FakeRenderer : IHudRenderer
    {
        public int Batch { get; set; }
        public bool Culled { get; set; }
    }

    static List<FakeRenderer> Renderers() => new List<FakeRenderer> {
        new FakeRenderer(), new FakeRenderer {Batch=1}, new FakeRenderer {Batch=2}, new FakeRenderer {Batch=1}
    };

    [Fact]
    public void EachGraphicAppearsOnceAndOrdinaryHudNeverContainsLabels()
    {
        var items = Renderers();
        var seen = new int[items.Count];
        HudIsolation.Render(items,2,pass =>
        {
            for (int i=0;i<items.Count;i++)
            {
                Assert.Equal(items[i].Batch != pass,items[i].Culled);
                if (!items[i].Culled) seen[i]++;
            }
        });
        Assert.All(seen,n => Assert.Equal(1,n));
        Assert.All(items,r => Assert.False(r.Culled));
    }

    [Theory]
    [InlineData(0,true)]
    [InlineData(1,true)]
    [InlineData(2,false)]
    public void FailedRenderOrMaskRebuildRestoresEveryRenderer(int broken, bool throws)
    {
        var items = Renderers();
        Assert.Throws<InvalidOperationException>(() => HudIsolation.Render(items,2,pass =>
        {
            if (pass != broken) return;
            if (throws) throw new InvalidOperationException("capture failed");
            items[0].Culled = false;
        }));
        Assert.All(items,r => Assert.False(r.Culled));
    }

    [Fact]
    public void APreviouslyHiddenGraphicMustNeverReappearInAnyCapture()
    {
        var hidden = new FakeRenderer { Batch = -1, Culled = true };
        var items = Renderers();
        items.Add(hidden);
        HudIsolation.Render(items,2,_ => Assert.True(hidden.Culled));
        Assert.True(hidden.Culled);
        Assert.Throws<InvalidOperationException>(() =>
            HudIsolation.Render(items,2,_ => hidden.Culled = false));
        Assert.True(hidden.Culled);
    }

    [Fact]
    public void BlockedDisabledOrOutOfCropHandlerCannotReceiveAnAnchoredPress()
    {
        var q = Label(Vec3.Forward);
        Assert.True(q.CanPick(805,243,true,true));
        Assert.False(q.CanPick(805,243,false,true));
        Assert.False(q.CanPick(805,243,true,false));
        Assert.False(q.CanPick(q.Right,243,true,true));
        Assert.Throws<ArgumentException>(() => Label(new Vec3(float.NaN,0,0)));
    }
}
