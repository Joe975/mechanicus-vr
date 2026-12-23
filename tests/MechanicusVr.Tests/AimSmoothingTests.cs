using System;
using MechanicusVr.Core;
using MechanicusVr.Xr;
using Xunit;
using Xunit.Abstractions;

public class AimSmoothingTests
{
    readonly ITestOutputHelper log;
    public AimSmoothingTests(ITestOutputHelper log) => this.log = log;

    static HandSample Pose(float yaw, float x = 0) => new HandSample {
        Active = true, AimValid = true, GripValid = true, Actions = HandActions.All,
        AimPosition = new Vec3(x,0,0), AimRotation = Quat.AxisAngle(Vec3.Up,yaw * (float)Math.PI / 180),
        GripPosition = new Vec3(x,1,0), GripRotation = Quat.Identity, Select = 1, StickX = .4f
    };

    // Horizontal spot in mm on a flat panel one metre ahead.
    static double Spot(HandSample sample)
    {
        var d = sample.AimRotation * Vec3.Forward;
        return 1000 * (sample.AimPosition.X + d.X / d.Z);
    }

    [Theory]
    [InlineData(60)]
    [InlineData(90)]
    [InlineData(120)]
    public void SmallTremorDropsWithoutFreezingFineAim(int hz)
    {
        var filter = new AimSmoothing();
        double raw = 0, steady = 0;
        for (int i = 0; i < hz * 2; i++)
        {
            float t = (float)i / hz;
            float wave = (float)Math.Sin(2*Math.PI*10*i/hz);
            var hand = Pose(.15f * wave, .001f * wave);
            double x = Spot(filter.Apply(hand,t));
            if (i < hz) continue;
            raw += Spot(hand) * Spot(hand);
            steady += x*x;
        }
        log.WriteLine("RMS {0:F3} -> {1:F3} mm", Math.Sqrt(raw/hz), Math.Sqrt(steady/hz));
        Assert.InRange(Math.Sqrt(steady/raw), .3, .6);
        var small = Pose(.15f);
        double first = Spot(filter.Apply(small,2));
        Assert.True(first < Spot(small));
        for (int i=1; i<=hz/5; i++)
            first = Spot(filter.Apply(small,2+(float)i/hz));
        Assert.InRange(Math.Abs(first-Spot(small)),0,.02);
    }

    [Fact]
    public void SmallBoardOscillationAlsoShrinksAfterPixelRounding()
    {
        // 193433-steady. At this board depth two pixels were about 0.4 degrees.
        var filter = new AimSmoothing();
        int[] offsets = { 0,2,2,0,-2,-2 };
        double total = 0;
        for (int i=0; i<90; i++)
        {
            var hand = filter.Apply(Pose(.2f * offsets[i%6]),i/60f);
            double x = Math.Round(Math.Atan(Spot(hand)/1000) * 180/Math.PI / .2);
            total += x*x;
        }
        log.WriteLine("Rounded board RMS {0:F3} px",Math.Sqrt(total/90));
        Assert.InRange(Math.Sqrt(total/90),0,1.2);
    }

    [Fact]
    public void FastSweepsAndTranslationFollowInTheSameSample()
    {
        var filter = new AimSmoothing();
        filter.Apply(Pose(0),0);
        for (int i=1; i<=20; i++)
        {
            var hand = Pose(i, .0001f*i);
            Assert.Equal(hand, filter.Apply(hand,i/120f));
        }
        var shift = Pose(20.1f,.02f);
        Assert.Equal(shift,filter.Apply(shift,.18f));
    }

    [Fact]
    public void OnlyAimChangesAndHandsAreIndependent()
    {
        var left = new AimSmoothing();
        var right = new AimSmoothing();
        left.Apply(Pose(0),0);
        var input = Pose(.2f,.002f);
        var result = left.Apply(input,.01f);
        Assert.InRange(result.AimPosition.X,.0001f,.0019f);
        Assert.InRange((result.AimRotation*Vec3.Forward).X,.0001f,.003f);
        Assert.Equal(input,right.Apply(input,.01f));
        result.AimRotation = input.AimRotation;
        result.AimPosition = input.AimPosition;
        Assert.Equal(input,result);
    }

    [Fact]
    public void SlowSweepMovesEverySampleAndSettlesWithoutOvershooting()
    {
        var filter = new AimSmoothing();
        double last = Spot(filter.Apply(Pose(0),0));
        for (int i=1; i<=90; i++)
        {
            var hand = Pose(.1f * Math.Min(i,72));
            double current = Spot(filter.Apply(hand,i/90f));
            Assert.True(current > last);
            Assert.InRange(Spot(hand)-current,0,4);
            last = current;
        }
        Assert.InRange(Spot(Pose(7.2f))-last,0,.02);
    }

    [Fact]
    public void RollAndQuaternionSignDoNotDefeatSmoothing()
    {
        var filter = new AimSmoothing();
        filter.Apply(Pose(0),0);
        var input = Pose(.2f);
        var q = input.AimRotation * Quat.AxisAngle(Vec3.Forward,1);
        input.AimRotation = new Quat(-q.X,-q.Y,-q.Z,-q.W);
        var result = filter.Apply(input,.01f);
        Assert.InRange(Spot(result),.1,2);
        Assert.InRange(Math.Abs((result.AimRotation*Vec3.Forward).Length-1),0,1e-6);
    }

    [Fact]
    public void ChangingEitherSpeedLimitTakesEffectImmediately()
    {
        var filter = new AimSmoothing();
        filter.Apply(Pose(0),0);
        var turn = Pose(.2f);
        Assert.Equal(turn,filter.Apply(turn,.01f,turnRate: 15));
        var shift = Pose(.2f,.002f);
        Assert.Equal(shift,filter.Apply(shift,.02f,travelRate: .15f));
        Assert.True(Spot(filter.Apply(Pose(.4f,.002f),.03f)) < Spot(Pose(.4f,.002f)));
    }

    [Fact]
    public void TrackingLossDisableAndClockResetForgetHistory()
    {
        var filter = new AimSmoothing();
        filter.Apply(Pose(0),0);
        var lost = Pose(.1f);
        lost.AimValid = false;
        Assert.Equal(lost,filter.Apply(lost,.01f));
        Assert.Equal(Pose(.2f),filter.Apply(Pose(.2f),.02f));
        Assert.Equal(Pose(.3f),filter.Apply(Pose(.3f),.03f,0));
        Assert.Equal(Pose(.4f),filter.Apply(Pose(.4f),.04f));
        Assert.Equal(Pose(.5f),filter.Apply(Pose(.5f),0));
        Assert.Equal(Pose(.6f),filter.Apply(Pose(.6f),1));
    }
}
