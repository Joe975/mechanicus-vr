using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using MechanicusVr.Core;
using MechanicusVr.Xr;
using Xunit;

public class VirtualHandTests
{
    readonly MemoryStream file = new MemoryStream();
    readonly List<string> log = new List<string>();
    readonly HandSample[] hands = new HandSample[2];
    readonly VirtualHandScript script;
    readonly Vec3 panel = new Vec3(-.4f, .3f, 1.4f);
    readonly Vec3 world = new Vec3(.5f, -.6f, .8f);

    public VirtualHandTests()
    {
        script = new VirtualHandScript(line => log.Add(line.ToString()));
        script.AimSeconds = 0;
        script.ClickSeconds = .1f;
    }

    void Append(string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        file.Position = file.Length;
        file.Write(bytes, 0, bytes.Length);
        script.Read(file);
    }

    void Frame(float now, Func<bool, int, int, Vec3> resolve = null) =>
        script.Tick(now, hands, resolve ?? ((isWorld, x, y) => isWorld ? world : panel));

    static void Hits(HandSample hand, Vec3 target)
    {
        Vec3 delta = target - hand.AimPosition;
        Vec3 ray = hand.AimRotation * Vec3.Forward;
        Near.Eq(1f, ray.Length);
        Near.Eq(target, hand.AimPosition + ray * delta.Length);
    }

    void Neutral()
    {
        foreach (var hand in hands)
        {
            Assert.True(hand.Active && hand.AimValid && hand.GripValid);
            Assert.Equal(0f, hand.Select);
            Assert.Equal(0f, hand.Squeeze);
            Assert.Equal(0f, hand.Confirm);
            Assert.Equal(0f, hand.Back);
            Assert.Equal(0f, hand.StickClick);
            Assert.Equal(0f, hand.StickX);
            Assert.Equal(0f, hand.StickY);
        }
    }

    [Fact]
    public void ReplacesBothLiveSamplesAndCastsFromMirroredOrigins()
    {
        hands[0].Squeeze = hands[1].Select = hands[1].StickX = 1;
        Append("L panel 23 45 click @menu\nworld 90 8\n");
        Frame(0);
        Neutral();
        Assert.True(hands[0].AimPosition.X < 0 && hands[1].AimPosition.X > 0);
        var select = new AnalogButton();
        var thresholds = new Thresholds().Sanitised;
        select.Update(true, hands[0].Select, thresholds);
        Frame(.1f, (isWorld, x, y) => !isWorld && x == 23 && y == 45 ? panel : Vec3.Zero);
        Hits(hands[0], panel);
        Neutral();
        Frame(.2f);
        Hits(hands[0], panel);
        select.Update(true, hands[0].Select, thresholds);
        Assert.True(select.Pressed);
        Assert.Equal(0, hands[1].Select);
        Frame(.4f);
        Frame(.5f);
        select.Update(true, hands[0].Select, thresholds);
        Assert.True(select.Released);
        Hits(hands[0], panel);
        Frame(.6f, (isWorld, x, y) => isWorld && x == 90 && y == 8 ? world : Vec3.Zero);
        Hits(hands[1], world);
        Neutral();
        Assert.Contains(log, s => s.Contains("\"marker\":\"menu\"") && s.Contains("\"status\":\"completed\""));
    }

    [Fact]
    public void DragMovesBeforeReleaseAndWaitPreservesOtherLevels()
    {
        Append("L grip down\nL stick -.2 .8\npanel 2 4 down\nwait .5\nworld 3 2\npanel 5 1 up\nrelease\n");
        Frame(0);
        Frame(.1f);
        Frame(.2f);
        Frame(.3f);
        Frame(.4f);
        Frame(.5f);
        Frame(.9f);
        Hits(hands[1], panel);
        Assert.Equal(1, hands[1].Select);
        Assert.Equal(1, hands[0].Squeeze);
        Assert.Equal(-.2f, hands[0].StickX);
        Assert.Equal(.8f, hands[0].StickY);
        Frame(1.1f);
        Frame(1.2f);
        Hits(hands[1], world);
        Assert.Equal(1, hands[1].Select);
        Frame(1.3f);
        Hits(hands[1], panel);
        Assert.Equal(1, hands[1].Select);
        Frame(1.4f);
        Assert.Equal(0, hands[1].Select);
        Frame(1.5f);
        Neutral();
    }

    [Fact]
    public void LosingSettingsCancelsQueuedClicksBeforeTheyCanReachMainMenu()
    {
        Append("L panel 1080 85 click @save\nwait 2\npanel 820 86 click @verify\n" +
               "panel 489 174 click @controls\npanel 1150 267 click @temporary\nback @cancel\n");
        Frame(0);
        Frame(.1f);
        Frame(.2f);
        Assert.Equal(1,hands[0].Select);
        script.Reset(overlayLost:true);
        script.Reset();
        for (int i=1; i<=20; i++)
        {
            Frame(i,(w,x,y) => throw new Exception("closed overlay target was resolved"));
            Neutral();
        }
        Assert.Equal(6,log.FindAll(s => s.Contains("\"status\":\"failed\"")).Count);
        Assert.DoesNotContain(log,s => s.Contains("\"status\":\"completed\""));
        Append("panel 600 330 click @fresh\n");
        Frame(21);
        Frame(22);
        Assert.Equal(1,hands[1].Select);
        Frame(23);
        Neutral();
        Assert.Contains(log,s => s.Contains("@fresh") && s.Contains("\"ok\":true"));
    }

    [Fact]
    public void OverlayLossDuringAWaitCannotResumeAPartialClick()
    {
        Append("wait 2 @delay\npanel 820 86 cli");
        Frame(0);
        Frame(.1f);
        script.Reset(overlayLost:true);
        Append("ck @stale\nL confirm down @fresh\n");
        Frame(3);
        Neutral();
        Frame(4);
        Assert.Equal(1,hands[0].Confirm);
        Assert.DoesNotContain(log,s => s.Contains("@stale") && s.Contains("started"));
    }

    [Fact]
    public void FocusLossCancelsHoldOnceAndPreservesUnreadCommandsAndPartialTail()
    {
        Append("\uFEFF# test\r\nL grip down\r\nstick 1 0\nworld 12 24 hold 2 @drag\nconfirm down\nback do");
        for (int i = 0; i <= 4; i++) Frame(i);
        Assert.Equal(1, hands[1].Select);
        script.Reset();
        script.Reset();
        script.Read(file);
        Frame(8);
        Neutral();
        Frame(9);
        Assert.Equal(1, hands[1].Confirm);
        Assert.Equal(0, hands[1].Select);
        Assert.Equal(0, hands[0].Squeeze);
        Frame(10);
        Assert.Equal(0, hands[1].Back);
        Append("wn\n");
        Frame(11);
        Assert.Equal(1, hands[1].Back);
        Assert.Single(log.FindAll(s => s.Contains("\"status\":\"failed\"") && s.Contains("\"marker\":\"drag\"")));
        Assert.Single(log.FindAll(s => s.Contains("grip down") && s.Contains("\"status\":\"started\"")));
    }

    [Fact]
    public void BackAndRecenterTriggerDifferentProductionOutcomesEvenAtLowFrameRate()
    {
        var button = new AnalogButton();
        var gesture = new TapOrHold();
        int taps = 0, holds = 0;
        Append("back\nrecenter\n");
        foreach (float t in new[] { 0f, .1f, .25f, .3f, .5f, 2f, 2.2f, 2.3f })
        {
            Frame(t);
            button.Update(true, hands[1].Back, new Thresholds().Sanitised);
            gesture.Update(true, button.Down, t, 1f);
            if (gesture.Tapped) taps++;
            if (gesture.Held) holds++;
        }
        Assert.Equal(1, taps);
        Assert.Equal(1, holds);
        Neutral();
    }

    [Theory]
    [InlineData("panel 4 5 click")]
    [InlineData("world 9 2 down")]
    [InlineData("pose 0 0 0 0 0 0")]
    [InlineData("stick NaN 0")]
    [InlineData("stick 0 2")]
    [InlineData("select hold -1")]
    [InlineData("wait Infinity")]
    [InlineData("back click typo")]
    [InlineData("mouse 100 200")]
    public void BadCommandOrMissingTargetFailsClosed(string text)
    {
        Append("L stickclick down\n" + text + " @bad\n");
        Frame(0);
        Frame(.1f);
        Assert.Equal(1, hands[0].StickClick);
        Frame(.2f, (w, x, y) => new Vec3(0, float.NaN, 1));
        Neutral();
        Frame(.3f);
        Neutral();
        Assert.Contains(log, s => s.Contains("\"marker\":\"bad\"") && s.Contains("\"status\":\"failed\""));
    }

    [Fact]
    public void RawPoseHandlesBackwardsAndVerticalAndSupportsAnalogLevels()
    {
        Append("pose .1 -.2 .3 0 0 -1\nselect .6\nL pose 0 0 0 0 2 0\nrelease\n");
        Frame(0);
        Frame(1);
        Near.Eq(new Vec3(.1f, -.2f, .3f), hands[1].AimPosition);
        Hits(hands[1], new Vec3(.1f, -.2f, -.7f));
        Frame(2);
        Assert.Equal(.6f, hands[1].Select);
        Frame(3);
        Hits(hands[0], Vec3.Up);
        Frame(4);
        Neutral();
    }

    [Fact]
    public void HoldOnTargetFiresOnceAndReleasesBeforeNextCommand()
    {
        Append("panel 42 16 hold .75 @end-turn\nconfirm down\n");
        var hold = new HoldToConfirm();
        int count = 0;
        for (int frame = 0; frame <= 8; frame++)
        {
            Frame(frame * .125f);
            var hand = hands[1];
            if (hand.Select > 0) Hits(hand, panel);
            if (hold.Update(hand.Select > 0, true, .125f)) count++;
        }
        Assert.Equal(1, count);
        Assert.Equal(1, hands[1].Select);
        Frame(1.125f);
        Neutral();
        Frame(1.25f);
        Assert.Equal(1, hands[1].Confirm);
    }

    [Fact]
    public void LosingTargetWhileSettlingDoesNotPressOrRepeat()
    {
        script.AimSeconds = .5f;
        Append("world 8 15 click @lost\n");
        Frame(0);
        Frame(.1f);
        Hits(hands[1], world);
        Frame(.4f);
        Neutral();
        Frame(.7f, (w, x, y) => new Vec3(float.NaN, 0, 0));
        Neutral();
        Frame(.9f);
        Neutral();
        Assert.Equal(2, log.Count);
        Assert.Contains("\"status\":\"failed\"", log[1]);
    }

    [Fact]
    public void ResetBeforePressCancelsScheduledEdgeAndDoesNotSkipWait()
    {
        Append("panel 5 6 click\nwait 2\nL confirm down\n");
        Frame(0);
        Frame(.1f);
        script.Reset();
        Frame(.2f);
        Neutral();
        Frame(.3f);
        script.Reset();
        Frame(.4f);
        Frame(2);
        Neutral();
        Frame(2.5f);
        Frame(2.6f);
        Assert.Equal(1, hands[0].Confirm);
        Assert.Equal(0, hands[1].Select);
        Assert.Single(log.FindAll(s => s.Contains("\"status\":\"failed\"")));
    }

    [Fact]
    public void IdleTimeoutReleasesRawLevelsOnceButLeavesExplicitWaitAlone()
    {
        script.IdleSeconds = .5f;
        Append("L grip down\nstick 1 0\nwait 1\n");
        Frame(0);
        Frame(.1f);
        Frame(.2f);
        Frame(.3f);
        Frame(1);
        Assert.Equal(1, hands[0].Squeeze);
        Assert.Equal(1, hands[1].StickX);
        Frame(1.3f);
        Frame(2);
        Neutral();
        Frame(3);
        Assert.Single(log.FindAll(s => s.Contains("idle timeout")));
    }
}
