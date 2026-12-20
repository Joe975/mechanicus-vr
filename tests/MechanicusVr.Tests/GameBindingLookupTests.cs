using System.Collections.Generic;
using MechanicusVr.Core;
using Xunit;

public class GameBindingLookupTests
{
    const int Build = GameBuild.Steam14431362;
    readonly Dictionary<string, int> prefs = new()
    {
        ["BINDING_PanCameraLeft"] = 'j',
        ["BINDING_PanCameraRight"] = 'l',
        ["BINDING_PanCameraDown"] = 'k',
        ["BINDING_PanCameraUp"] = 'i',
        ["BINDING_ActionNoosphere"] = 0x20
    };

    int Read(string name, int fallback) => prefs.TryGetValue(name, out int value) ? value : fallback;

    [Fact]
    public void ReadsCurrentUnityCodesByPinnedNames()
    {
        var pan = GameBindingLookup.Pan(Build, Read);
        Assert.True(pan.Valid);
        Assert.True(pan.Same(new PanBindings('j', 'l', 'k', 'i')));
        Assert.True(GameBindingLookup.TryNoosphere(Build, Read, out int key, out int vk));
        Assert.Equal((32, 32), (key, vk));
        prefs["BINDING_ActionNoosphere"] = 'p';
        Assert.True(GameBindingLookup.TryNoosphere(Build, Read, out key, out vk));
        Assert.Equal((112, 80), (key, vk));
        prefs["BINDING_PanCameraDown"] = '2';
        Assert.Equal(0x32, GameBindingLookup.Pan(Build, Read).Down);
    }

    [Fact]
    public void UnknownBuildNeverReadsPreferences()
    {
        int Fail(string name, int fallback) => throw new System.Exception(name);
        Assert.False(GameBindingLookup.Pan(0, Fail).Valid);
        Assert.False(GameBindingLookup.TryNoosphere(0, Fail, out _, out _));
    }

    [Fact]
    public void MissingOrConflictingBindingsNeverDefaultToWASDOrSpace()
    {
        prefs.Remove("BINDING_ActionNoosphere");
        Assert.False(GameBindingLookup.TryNoosphere(Build, Read, out _, out _));
        prefs.Remove("BINDING_PanCameraUp");
        Assert.False(GameBindingLookup.Pan(Build, Read).Valid);
        prefs["BINDING_PanCameraUp"] = 'j';
        Assert.False(GameBindingLookup.Pan(Build, Read).Valid);
    }

    [Theory]
    [InlineData(27)]
    [InlineData(304)]
    [InlineData(323)]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(65)]
    public void UnsupportedCodesFailClosed(int value)
    {
        prefs["BINDING_PanCameraRight"] = prefs["BINDING_ActionNoosphere"] = value;
        Assert.False(GameBindingLookup.Pan(Build, Read).Valid);
        Assert.False(GameBindingLookup.TryNoosphere(Build, Read, out int code, out int vk));
        Assert.Equal((0, 0), (code, vk));
    }

    [Fact]
    public void ArrowMessagesUseExtendedBitOnBothEdges()
    {
        var keys = new PanBindings(276, 275, 274, 273);
        Assert.True(keys.Valid);
        Assert.Equal(0x25, GameBindingLookup.VirtualKey(keys.Left));
        Assert.Equal(0x27, GameBindingLookup.VirtualKey(keys.Right));
        Assert.Equal(0x28, GameBindingLookup.VirtualKey(keys.Down));
        Assert.Equal(0x26, GameBindingLookup.VirtualKey(keys.Up));
        Assert.Equal(0x01480001, GameBindingLookup.KeyLParam(0x26, 0x48, false));
        Assert.Equal(unchecked((int)0xc1480001), GameBindingLookup.KeyLParam(0x26, 0x48, true));
        Assert.Equal(KeyNames.KeyLParam(1, true), GameBindingLookup.KeyLParam(27, 1, true));
    }
}
