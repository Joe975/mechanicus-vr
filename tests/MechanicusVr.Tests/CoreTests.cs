using System;
using System.IO;
using System.Text.Json;
using MechanicusVr.Core;
using Xunit;

public class GameBuildTests
{
    [Fact]
    public void KnownBuildNeedsBothFiles()
    {
        Assert.Equal(GameBuild.Steam14431362,
            GameBuild.Identify(GameBuild.AssemblyCSharp14431362, GameBuild.UnityPlayer14431362));
        Assert.Equal(GameBuild.Steam14431362,
            GameBuild.Identify(GameBuild.AssemblyCSharp14431362.ToLowerInvariant(), " " + GameBuild.UnityPlayer14431362 + "\n"));
    }

    [Theory]
    [InlineData(null, GameBuild.UnityPlayer14431362)]
    [InlineData(GameBuild.AssemblyCSharp14431362, null)]
    [InlineData(GameBuild.AssemblyCSharp14431362, "")]
    [InlineData(GameBuild.UnityPlayer14431362, GameBuild.AssemblyCSharp14431362)]
    [InlineData("D7AC0E1F", GameBuild.UnityPlayer14431362)]
    public void AnythingElseFailsClosed(string assembly, string player) =>
        Assert.Equal(GameBuild.Unknown, GameBuild.Identify(assembly, player));
}

public class HoldToConfirmTests
{
    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(-1f)]
    public void InvalidDurationCannotBypassTheGuardOrDisableIt(float duration)
    {
        var h = new HoldToConfirm { HoldSeconds = duration };
        Assert.False(h.Update(true,true,.25f));
        Assert.InRange(h.Progress,.33f,.34f);
        Assert.True(h.Update(true,true,.5f));
        Assert.Equal(1f,h.Progress);
    }

    [Fact]
    public void CompletionStaysFullThroughALiveHoldDurationChange()
    {
        var h = new HoldToConfirm();
        Assert.True(h.Update(true,true,.75f));
        h.HoldSeconds = 2f;
        Assert.False(h.Update(true,true,.1f));
        Assert.Equal(1f,h.Progress);
    }

    [Fact]
    public void FiresOnceAfterTheHoldOnTarget()
    {
        var h = new HoldToConfirm { HoldSeconds = 0.75f };
        Assert.False(h.Update(true, true, 0.25f));
        Assert.False(h.Update(true, true, 0.25f));
        Assert.InRange(h.Progress, 0.66f, 0.67f);
        Assert.True(h.Update(true, true, 0.25f));
        Assert.Equal(1f, h.Progress);
        Assert.False(h.Update(true, true, 1f));   // still held: no repeat
        Assert.False(h.Update(false, true, 0.1f));
        Assert.Equal(0f, h.Progress);
    }

    [Fact]
    public void ReleaseBeforeTheEndCancels()
    {
        var h = new HoldToConfirm { HoldSeconds = 0.75f };
        Assert.False(h.Update(true, true, 0.5f));
        Assert.False(h.Update(false, true, 0.1f));
        Assert.False(h.Update(true, true, 0.5f));   // timer restarted
        Assert.True(h.Update(true, true, 0.3f));
    }

    [Fact]
    public void LeavingTheTargetCancelsUntilRelease()
    {
        var h = new HoldToConfirm { HoldSeconds = 0.75f };
        h.Update(true, true, 0.5f);
        Assert.False(h.Update(true, false, 0.1f));
        Assert.Equal(0f, h.Progress);
        Assert.False(h.Update(true, true, 5f));     // back on target but not re-pressed
        h.Update(false, true, 0.1f);
        h.Update(true, true, 0.5f);
        Assert.True(h.Update(true, true, 0.3f));
    }

    [Fact]
    public void APressThatStartsElsewhereNeverCounts()
    {
        var h = new HoldToConfirm { HoldSeconds = 0.75f };
        Assert.False(h.Update(true, false, 0.1f));
        Assert.False(h.Update(true, true, 2f));     // dragged onto the button
        Assert.False(h.Holding);
    }

    [Fact]
    public void BadTimestepsDoNotAdvanceAndZeroHoldFiresOnPress()
    {
        var h = new HoldToConfirm { HoldSeconds = 0.75f };
        Assert.False(h.Update(true, true, float.NaN));
        Assert.False(h.Update(true, true, -3f));
        Assert.Equal(0f, h.HeldFor);
        var instant = new HoldToConfirm { HoldSeconds = 0f };
        Assert.True(instant.Update(true, true, 0f));
        Assert.Equal(1f, instant.Progress);
        Assert.False(instant.Update(true, true, 0f));
    }
}

public class LiveConfigTests
{
    [Fact]
    public void ReloadsOnceAndRetriesWhileAWriterHoldsTheFile()
    {
        var path = Path.GetTempFileName();
        try
        {
            DateTime stamp = default, first = new DateTime(2026, 12, 20), next = first.AddSeconds(1);
            int loads = 0;
            void Reload() { File.ReadAllLines(path); loads++; }
            Assert.False(LiveConfig.Poll(ref stamp, first, Reload));
            using (File.Open(path, FileMode.Open, FileAccess.Write, FileShare.None))
                Assert.False(LiveConfig.Poll(ref stamp, next, Reload));
            Assert.Equal(first, stamp);
            Assert.True(LiveConfig.Poll(ref stamp, next, Reload));
            Assert.Equal(1, loads);
            Assert.False(LiveConfig.Poll(ref stamp, next, Reload));
            Assert.Equal(1, loads);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void OtherErrorsPropagate()
    {
        DateTime stamp = new DateTime(2026, 12, 20);
        var e = Assert.Throws<IOException>(() =>
            LiveConfig.Poll(ref stamp, stamp.AddSeconds(1), () => throw new IOException("unrelated")));
        Assert.Equal("unrelated", e.Message);
    }
}

public class JsonLineTests
{
    [Fact]
    public void WritesValidJsonWithEscapes()
    {
        var line = new JsonLine()
            .Str("name", "Main \"Camera\"\\x\n\t\u0001")
            .Num("fov", 42.5)
            .Num("bad", double.NaN)
            .Int("mask", -1)
            .Bool("hdr", true)
            .Str("none", null)
            .Strs("parts", new[] { "PostProcessLayer", null })
            .Obj("inner", new JsonLine().Int("a", 1))
            .Objs("list", new[] { new JsonLine().Str("b", "c"), new JsonLine() })
            .ToString();
        using var doc = JsonDocument.Parse(line);
        var r = doc.RootElement;
        Assert.Equal("Main \"Camera\"\\x\n\t\u0001", r.GetProperty("name").GetString());
        Assert.Equal(42.5, r.GetProperty("fov").GetDouble());
        Assert.Equal(JsonValueKind.Null, r.GetProperty("bad").ValueKind);
        Assert.Equal(-1, r.GetProperty("mask").GetInt32());
        Assert.True(r.GetProperty("hdr").GetBoolean());
        Assert.Equal(JsonValueKind.Null, r.GetProperty("none").ValueKind);
        Assert.Equal(2, r.GetProperty("parts").GetArrayLength());
        Assert.Equal(1, r.GetProperty("inner").GetProperty("a").GetInt32());
        Assert.Equal("c", r.GetProperty("list")[0].GetProperty("b").GetString());
        Assert.DoesNotContain('\n', line);
    }

    [Fact]
    public void NumbersIgnoreTheCurrentCulture()
    {
        var old = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
            Assert.Equal("{\"x\":0.5}", new JsonLine().Num("x", 0.5).ToString());
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = old; }
    }
}

public class DriverTests
{
    [Theory]
    [InlineData("buttons", Verb.Buttons, null)]
    [InlineData("  PROBE ", Verb.Probe, null)]
    [InlineData("quit", Verb.Quit, null)]
    [InlineData("click New Game", Verb.Click, "New Game")]
    [InlineData("shot main_menu-1", Verb.Shot, "main_menu-1")]
    public void ParsesCommands(string line, Verb verb, string arg)
    {
        Assert.True(DriverCommand.TryParse(line, out var c, out var error), error);
        Assert.Equal(verb, c.Verb);
        if (arg != null) Assert.Equal(arg, c.Arg);
    }

    [Fact]
    public void ParsesWaitWithInvariantNumbers()
    {
        Assert.True(DriverCommand.TryParse("wait 2.5", out var c, out _));
        Assert.Equal(Verb.Wait, c.Verb);
        Assert.Equal(2.5f, c.Seconds);
    }

    [Fact]
    public void ParsesUntilButtonsWithALimit()
    {
        Assert.True(DriverCommand.TryParse("until-buttons 180", out var c, out _));
        Assert.Equal(Verb.UntilButtons, c.Verb);
        Assert.Equal(180f, c.Seconds);
        Assert.False(DriverCommand.TryParse("until-buttons", out _, out var error));
        Assert.StartsWith("until-buttons needs seconds", error);
        Assert.False(DriverCommand.TryParse("until-buttons 900", out _, out _));
    }

    [Theory]
    [InlineData("")]
    [InlineData("# a comment")]
    [InlineData("click")]
    [InlineData("shot ../../evil")]
    [InlineData("shot a b")]
    [InlineData("wait -1")]
    [InlineData("wait NaN")]
    [InlineData("wait 601")]
    [InlineData("buttons now")]
    [InlineData("format c:")]
    [InlineData("mouse")]
    [InlineData("mouse 10")]
    [InlineData("mouse 10 20 30")]
    [InlineData("mouse -1 20")]
    [InlineData("mouse 1.5 20")]
    [InlineData("key")]
    [InlineData("key ctrl")]
    [InlineData("key f13")]
    public void RejectsBadLines(string line) =>
        Assert.False(DriverCommand.TryParse(line, out _, out _));

    [Theory]
    [InlineData("eyes hold-1", Verb.Eyes, "hold-1")]
    [InlineData("mirror m_1", Verb.Mirror, "m_1")]
    [InlineData("head Yaw", Verb.Head, "Yaw")]
    [InlineData("head none", Verb.Head, "None")]
    public void ParsesStereoCheckCommands(string line, Verb verb, string arg)
    {
        Assert.True(DriverCommand.TryParse("timescale 0", out var ts, out _));
        Assert.Equal(Verb.TimeScale, ts.Verb);
        Assert.Equal(0f, ts.Seconds);
        Assert.True(DriverCommand.TryParse(line, out var c, out var error), error);
        Assert.Equal(verb, c.Verb);
        Assert.Equal(arg, c.Arg);
    }

    [Theory]
    [InlineData("eyes")]
    [InlineData("eyes ../x")]
    [InlineData("mirror a b")]
    [InlineData("head")]
    [InlineData("head spin")]
    [InlineData("timescale")]
    [InlineData("timescale -1")]
    [InlineData("timescale 11")]
    public void RejectsBadStereoCheckCommands(string line) =>
        Assert.False(DriverCommand.TryParse(line, out _, out _));

    [Fact]
    public void ParsesUntilAndClickWhileWithSecondsThenTarget()
    {
        Assert.True(DriverCommand.TryParse("until 60 *Validate it", out var u, out var e1), e1);
        Assert.Equal(Verb.Until, u.Verb);
        Assert.Equal(60f, u.Seconds);
        Assert.Equal("*Validate it", u.Arg);
        Assert.True(DriverCommand.TryParse("click-while 120 */BtnContinue", out var c, out var e2), e2);
        Assert.Equal(Verb.ClickWhile, c.Verb);
        Assert.Equal("*/BtnContinue", c.Arg);
        Assert.False(DriverCommand.TryParse("until 60", out _, out _));
        Assert.False(DriverCommand.TryParse("until x Close", out _, out _));
        Assert.False(DriverCommand.TryParse("click-while 0 Close", out _, out _));
        Assert.False(DriverCommand.TryParse("click-while 900 Close", out _, out _));
    }

    [Fact]
    public void ClickWhileClicksEachReappearanceAndEndsAfterQuiet()
    {
        var w = new ClickWhile(0f, 30f);
        Assert.Equal(ClickWhileStep.Click, w.Update(0f, true));
        Assert.Equal(ClickWhileStep.Wait, w.Update(0.5f, true));      // rate limit
        Assert.Equal(ClickWhileStep.Wait, w.Update(1.5f, false));     // text animating: button gone briefly
        Assert.Equal(ClickWhileStep.Click, w.Update(2.0f, true));
        Assert.Equal(ClickWhileStep.Wait, w.Update(6.9f, false));
        Assert.Equal(ClickWhileStep.Done, w.Update(7.0f, false));     // absent for QuietSeconds
        Assert.Equal(2, w.Clicks);
    }

    [Fact]
    public void ClickWhileFailsWhenTheTargetKeepsComingBack()
    {
        var w = new ClickWhile(0f, 10f);
        for (float t = 0f; t < 10f; t += 1f) Assert.NotEqual(ClickWhileStep.Fail, w.Update(t, true));
        Assert.Equal(ClickWhileStep.Fail, w.Update(10f, true));
        var never = new ClickWhile(0f, 10f);
        Assert.Equal(ClickWhileStep.Done, never.Update(5f, false));    // never appeared: done after the quiet time
    }

    [Fact]
    public void ButtonMatchAcceptsAUniquePathSuffix()
    {
        var paths = new[] { "UI/Canvas/A/BtnContinue", "UI/Canvas/B/BtnClose", "UI/Canvas/C/BtnClose" };
        var labels = new[] { "", "", "" };
        Assert.Equal(0, ButtonMatch.Find(paths, labels, "*/BtnContinue", out _));
        Assert.Equal(-1, ButtonMatch.Find(paths, labels, "*/BtnClose", out var two));
        Assert.Contains("2 button paths", two);
        Assert.Equal(-1, ButtonMatch.Find(paths, labels, "*/BtnOk", out var none));
        Assert.Contains("no button path", none);
    }

    [Fact]
    public void ParsesMouseClicksInClientPixels()
    {
        Assert.True(DriverCommand.TryParse("mouse 640 655", out var c, out var error), error);
        Assert.Equal(Verb.Mouse, c.Verb);
        Assert.Equal(640, c.X);
        Assert.Equal(655, c.Y);
    }

    [Theory]
    [InlineData("key esc", 0x1B)]
    [InlineData("key Escape", 0x1B)]
    [InlineData("key space", 0x20)]
    [InlineData("key enter", 0x0D)]
    [InlineData("key e", 0x45)]
    [InlineData("key 1", 0x31)]
    [InlineData("key f1", 0x70)]
    [InlineData("key f12", 0x7B)]
    public void ParsesKeysToVirtualKeyCodes(string line, int vk)
    {
        Assert.True(DriverCommand.TryParse(line, out var c, out var error), error);
        Assert.Equal(Verb.Key, c.Verb);
        Assert.Equal(vk, c.X);
    }

    [Fact]
    public void BuildsWindowMessageParameters()
    {
        Assert.Equal(640 | (655 << 16), KeyNames.MouseLParam(640, 655));
        Assert.Equal(1 | (0x01 << 16), KeyNames.KeyLParam(0x01, false));
        Assert.Equal(unchecked((int)0xC0010001), KeyNames.KeyLParam(0x01, true));
    }

    [Fact]
    public void NewLinesReadsAppendsOnceAndRestartsOnReplacement()
    {
        int consumed = 0;
        Assert.Equal(new[] { "a", "b" }, DriverCommand.NewLines(new[] { "a", "b" }, ref consumed));
        Assert.Empty(DriverCommand.NewLines(new[] { "a", "b" }, ref consumed));
        Assert.Equal(new[] { "c" }, DriverCommand.NewLines(new[] { "a", "b", "c" }, ref consumed));
        Assert.Equal(new[] { "x" }, DriverCommand.NewLines(new[] { "x" }, ref consumed));
    }

    [Fact]
    public void ButtonMatchPrefersPathThenExactLabelThenUniqueSubstring()
    {
        var paths = new[] { "Menu/New", "Menu/Load", "Menu/Settings", "Menu/Loadout" };
        var labels = new[] { "New Game", "Load", "Settings", "Loadout" };
        Assert.Equal(2, ButtonMatch.Find(paths, labels, "Menu/Settings", out _));
        Assert.Equal(1, ButtonMatch.Find(paths, labels, "load", out _));        // exact beats substring
        Assert.Equal(0, ButtonMatch.Find(paths, labels, "new", out _));
        Assert.Equal(-1, ButtonMatch.Find(paths, labels, "oa", out var ambiguous));
        Assert.Contains("2 buttons", ambiguous);
        Assert.Equal(-1, ButtonMatch.Find(paths, labels, "Quit", out var none));
        Assert.Contains("no button", none);
        Assert.Equal(-1, ButtonMatch.Find(paths, new string[] { null, "", null, null }, "x", out _));
    }
}
