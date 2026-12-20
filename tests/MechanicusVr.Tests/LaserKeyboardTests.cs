using System.Collections.Generic;
using System.IO;
using System.Text;
using MechanicusVr.Core;
using MechanicusVr.Xr;
using Xunit;

public class LaserKeyboardTests
{
    readonly LaserKeyboard keys = new LaserKeyboard();
    static readonly KeyGrid Grid = KeyGrid.Place(1280, 720, 210, 260, .66f, .4f, .05f);

    [Fact]
    public void PaintedCapsAreTheEntireHitAreaIncludingWideKeys()
    {
        var caps = new HashSet<char>();
        for (int i = 0; i < KeyGrid.Count; ++i)
        {
            char key = Grid.Cap(i, out int x, out int y, out int w, out int h);
            Assert.True(caps.Add(key));
            Assert.Equal(key, Grid.Hit(x, y));
            Assert.Equal(key, Grid.Hit(x+w-1, y+h-1));
            Assert.Equal('\0', Grid.Hit(x-1, y));
            Assert.Equal('\0', Grid.Hit(x+w, y));
            Assert.Equal('\0', Grid.Hit(x, y-1));
            Assert.Equal('\0', Grid.Hit(x, y+h));
            Assert.NotEmpty(KeyGrid.Label(key, true));
        }
        Assert.True(caps.SetEquals("abcdefghijklmnopqrstuvwxyz0123456789+- ^#\b\x1b\r"));
        Assert.Equal('\0', Grid.Hit(-1, 0));
        Assert.Equal('\0', Grid.Hit(1280, 720));
    }

    [Fact]
    public void KeepsFieldVisibleOrDeclinesToOpen()
    {
        Assert.True(Grid.Y > 260);
        Assert.Equal(0, KeyGrid.Place(1280, 720, 500, 540, .66f, .4f, .05f).Y);
        Assert.Equal(0, KeyGrid.Place(1280, 720, 200, 540, .66f, .4f, .05f).W);
        Assert.Equal(0, KeyGrid.Place(1280, 720, -20, 45, .66f, .4f, .05f).W);
        Assert.Equal(0, KeyGrid.Place(1280, 720, 200, 220, float.NaN, .4f, .05f).W);
        Assert.False(keys.Capture(0, "menu", Grid, true));
        Assert.False(keys.Capture(42, "menu", default, true));
        Assert.False(keys.Visible);
    }

    void Open()
    {
        Assert.True(keys.Capture(42, "menu", Grid, true));
        Assert.Equal('\0', Edge(0));
    }

    char Edge(int down, char hit = 'a', int tracked = 3, bool cancel = false, bool back = false)
    {
        keys.Painted();
        return keys.Update(down, tracked, hit, hit, cancel, back);
    }

    char Tap(char key)
    {
        Assert.Equal('\0', Edge(1, key));
        Assert.Equal('\0', Edge(1, key));
        return Edge(0, key);
    }

    [Fact]
    public void OpeningHoldCannotTypeAndCaseOnlyChangesLetters()
    {
        Assert.True(keys.Capture(42, "menu", Grid, false));
        Assert.Equal('\0', Edge(1));
        Assert.Equal('\0', Edge(0));
        Assert.Equal('a', Tap('a'));
        Assert.Equal(KeyGrid.Case, Tap(KeyGrid.Case));
        Assert.Equal('A', Tap('a'));
        foreach (char c in " +-09\b#") Assert.Equal(c, Tap(c));
        Tap(KeyGrid.Case);
        Assert.Equal('a', Tap('a'));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(8)]
    public void OnlyReleaseOnOriginalCapFromSameTrackedHandTypes(int button)
    {
        Open();
        int hand = button == 2 || button == 8 ? 1 : 0;
        keys.Painted();
        Assert.Equal('\0', keys.Update(button, 3, 'a', 'b', false, false));
        Assert.Equal(hand, keys.Hand);
        keys.Painted();
        Assert.Equal(hand == 0 ? 'a' : 'b', keys.Update(0, 3, 'a', 'b', false, false));
        Assert.Equal('\0', Edge(0));
        Edge(button);
        Assert.Equal('\0', Edge(0, tracked: 3 ^ (1 << hand)));
        Edge(button);
        Edge(button, 'b');
        Assert.Equal('\0', Edge(0));
        Edge(button);
        Assert.Equal('\0', Edge(0,'b'));
        Edge(button, '\0');
        Assert.Equal('\0', Edge(0));
        Edge(button);
        Edge(button, cancel: true);
        Assert.Equal('\0', Edge(0));
        Edge(button);
        Edge(3);
        Assert.Equal('\0', Edge(0));
        Edge(button);
        Edge(button == 1 ? 4 : 1);
        Assert.Equal('\0', Edge(0));
    }

    [Fact]
    public void MissingEyeDrawAndFieldLossCannotCompleteAPress()
    {
        Open();
        Edge(1);
        Assert.Equal('\0', keys.Update(0, 3, 'a', 'a', false, false));
        Assert.Equal('\0', Tap('a')); // fresh neutral needed
        Assert.Equal('a', Tap('a'));
        Edge(2);
        Assert.True(keys.Capture(0, "menu", default, false));
        Assert.False(keys.Visible);
        Assert.Equal('\0', Edge(0));
        Assert.True(keys.Capture(0, "menu", default, true));
        Assert.False(keys.Capture(0, "menu", default, true));
    }

    [Fact]
    public void ContextFieldLayoutAndTrackingLossCancelPendingRelease()
    {
        Open();
        Tap(KeyGrid.Case);
        Edge(1);
        keys.Capture(43, "menu", Grid, true);
        Assert.False(keys.Upper);
        Assert.Equal('\0', Edge(0));
        Edge(1);
        keys.Capture(43, "pause", Grid, true);
        Assert.Equal('\0', Edge(0));
        Edge(1);
        keys.Capture(43, "pause", KeyGrid.Place(1280,720,500,540,.66f,.4f,.05f), true);
        Assert.Equal('\0', Edge(0));
        Edge(1);
        keys.Reset();
        Assert.False(keys.Visible);
        Assert.Equal('\0', keys.Pressed);
        Assert.True(keys.Capture(0, "menu", default, false));
        Assert.True(keys.Capture(0, "menu", default, true));
        Assert.False(keys.Capture(0, "menu", default, true));
    }

    [Fact]
    public void DismissalSwallowsTheNextHeldTriggerAndNeedsRefocus()
    {
        foreach (char action in new[] { KeyGrid.Done, KeyGrid.Hide, '\0' })
        {
            Open();
            if (action == '\0') Assert.Equal('\0', Edge(0, back: true));
            else Assert.Equal(action, Tap(action));
            Assert.False(keys.Visible);
            Assert.True(keys.Capture(42, "menu", Grid, false));
            Assert.True(keys.Capture(42, "menu", Grid, true));
            Assert.False(keys.Capture(42, "menu", Grid, true));
            Assert.False(keys.Visible);
            Assert.False(keys.Capture(0, "menu", default, true));
        }
    }

    [Theory]
    [InlineData("L", 0)]
    [InlineData("R", 1)]
    public void ScriptCanOnlyTypeByPointingTheActualRayAtACap(string side, int index)
    {
        var panel = new Surface(new Vec3(.1f,.15f,1.1f), Quat.AxisAngle(Vec3.Right, .25f), 1.68f, 1280, 720);
        char expected = Grid.Cap(10, out int x, out int y, out int w, out int h);
        Assert.Equal('q', expected);
        var script = new VirtualHandScript(_ => { });
        using (var data = new MemoryStream(Encoding.UTF8.GetBytes($"{side} panel {x+w/2} {y+h/2} click\n")))
            script.Read(data);
        var samples = new HandSample[2];
        var select = new AnalogButton();
        var typed = new List<char>();
        Open();
        foreach (float time in new[] { 0, .1f, .2f, .35f, .5f })
        {
            script.Tick(time, samples, (_, px, py) => panel.Pixel(px, py));
            var s = samples[index];
            select.Update(s.Active && s.AimValid, s.Select, new Thresholds());
            char hit = panel.Hit(s.AimPosition, s.AimRotation * Vec3.Forward, out int px, out int py, out _)
                ? Grid.Hit(px, py) : '\0';
            keys.Painted();
            char result = keys.Update(select.Down ? 1 << index : 0, 3,
                index == 0 ? hit : '\0', index == 1 ? hit : '\0', false, false);
            if (result != '\0') typed.Add(result);
        }
        Assert.Equal(expected, Assert.Single(typed));
    }
}
