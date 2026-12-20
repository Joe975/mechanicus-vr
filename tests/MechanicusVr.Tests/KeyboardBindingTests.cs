using System.Collections.Generic;
using MechanicusVr.Core;
using Xunit;

public class KeyboardBindingTests
{
    const string Settings = "GameContextBattleControlMe GameContextDungeonPauseMenu GameContextSettings:panel";
    static readonly KeyGrid Grid = KeyGrid.Place(1280,720,306,394,.66f,.4f,.05f,binding:true);
    readonly LaserKeyboard keys = new LaserKeyboard();

    char Tick(int down = 0, bool back = false, int tracked = 3, char cap = 'K')
    {
        keys.Painted();
        return keys.Update(down, tracked, cap, cap, false, back);
    }

    [Fact]
    public void PressAnyKeyIsModalEvenWithoutASelectedTextField()
    {
        Assert.True(keys.Capture(0, Settings, default, true, modal:true));
        Assert.False(keys.Visible);
        Assert.True(keys.Capture(0, Settings, default, false));
        Assert.True(keys.Capture(0, Settings, default, true));
        Assert.False(keys.Capture(0, Settings, default, true));
    }

    [Fact]
    public void PauseSettingsBackRequestsCancelInsteadOfSendingEscape()
    {
        Assert.True(keys.Capture(73, Settings, Grid, true));
        Tick();
        Assert.Equal(KeyGrid.Cancel, Tick(back:true));
    }

    [Fact]
    public void OnlyPinnedSettingsPanelCanSend()
    {
        Assert.True(KeyboardBinding.Settings(GameBuild.Steam14431362, Settings));
        Assert.True(KeyboardBinding.Settings(GameBuild.Steam14431362, "GameContextSettings:panel"));
        Assert.False(KeyboardBinding.Settings(GameBuild.Unknown, Settings));
        Assert.True(KeyboardBinding.SettingsLayer(GameBuild.Steam14431362, "GameContextSettings GameContextDialog:panel"));
        Assert.False(KeyboardBinding.SettingsLayer(GameBuild.Steam14431362, "OtherGameContextSettings:panel"));
        foreach (string c in new[]{null, "OtherGameContextSettings:panel", "GameContextSettings:table",
            "GameContextSettings GameContextDialog:panel", "GameContextSettingsExtra:panel"})
            Assert.False(KeyboardBinding.Settings(GameBuild.Steam14431362, c));
    }

    [Fact]
    public void OnlyVisibleBindingCapsCanBeSelected()
    {
        var labels = new HashSet<char>();
        for (int i = 0; i < KeyGrid.Count; i++)
        {
            char cap = Grid.Cap(i,out int x,out int y,out int w,out int h);
            Assert.Equal(cap, Grid.Hit(x+w/2,y+h/2));
            Assert.Equal('\0',Grid.Hit(x-1,y));
            if (cap == '\0') continue;
            labels.Add(cap);
            if (cap != KeyGrid.Cancel)
                Assert.NotEqual(0, KeyboardBinding.VirtualKey(KeyboardBinding.Code(cap)));
        }
        Assert.True(labels.SetEquals("ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789 \b\x7f"));
        Assert.Equal('Q',Grid.Hit(262,520));
        Assert.Equal(KeyGrid.Cancel,Grid.Hit(976,691));
        Assert.Equal('\0',Grid.Hit(304,691)); // no Case in binding mode
        Assert.Equal('\0',Grid.Hit(981,160)); // binding row behind prompt
    }

    [Fact]
    public void ModalDoesNotBorrowTheOpeningHoldOrAnotherHandsRelease()
    {
        keys.Capture(73, Settings, Grid, false);
        Tick(1);
        Assert.Equal('\0', Tick());
        Tick(4);
        Assert.Equal('\0', Tick());
        Tick(1);
        Assert.Equal('\0', Tick(tracked:2));
        Tick(2);
        Assert.Equal('\0', Tick(cap:'X'));
        Tick(2);
        keys.Capture(74, Settings, Grid, true);
        Assert.Equal('\0', Tick());
        Tick(1);
        Assert.Equal('K', Tick());
        Tick(2, cap:KeyGrid.Cancel);
        Assert.Equal(KeyGrid.Cancel, Tick(cap:KeyGrid.Cancel));
        Assert.Equal('\0', keys.Update(0,3,'A','Q',false,true)); // no intervening draw
    }

    readonly KeyboardBinding request = new KeyboardBinding();
    readonly List<int> messages = new List<int>();
    bool Post(int key, bool up)
    {
        messages.Add(up ? -key : key);
        return true;
    }

    [Theory]
    [InlineData("Q",81)]
    [InlineData("Z",90)]
    [InlineData("Alpha7",55)]
    [InlineData("Space",32)]
    [InlineData("Backspace",8)]
    public void CancelResubmitsTheLiveBindingAndVerifiesAfterTheNativeRefresh(string old, int vk)
    {
        Assert.True(request.Begin(KeyGrid.Cancel,old,"D",0,Post));
        Assert.False(request.Begin('T',old,null,0,Post));
        Assert.Null(request.Poll(Post,.1f,1,true,true,true,false,false,false,old));
        Assert.Equal(new[]{vk,-vk},messages);
        Assert.Null(request.Poll(Post,.2f,1,true,false,false,true,false,false,old));
        Assert.Equal("kept",request.Poll(Post,.3f,1,true,false,false,false,true,true,old));
    }

    [Fact]
    public void UnsupportedOldCodeRequiresAnotherActualDuplicate()
    {
        Assert.False(request.Begin(KeyGrid.Cancel,"F11",null,0,Post));
        Assert.False(request.Begin(KeyGrid.Cancel,"LeftShift","Escape",0,Post));
        Assert.Empty(messages);
        Assert.True(request.Begin(KeyGrid.Cancel,"LeftShift","J",0,Post));
        Assert.Equal("J",request.Requested);
        request.Poll(Post,.1f,1,true,true,true,false,false,false,"LeftShift");
        Assert.Equal("kept",request.Poll(Post,.2f,1,true,false,false,true,true,true,"LeftShift"));
    }

    [Theory]
    [InlineData('K',"K",false,"bound")]
    [InlineData('2',"Alpha2",false,"bound")]
    [InlineData('K',"Q",true,"duplicate")]
    [InlineData('Q',"Q",false,"duplicate")]
    [InlineData('K',"Q",false,"mismatch")]
    [InlineData(KeyGrid.Cancel,"K",true,"mismatch")]
    public void NativeLabelIsIndependentOfUnityDelivery(char cap, string after, bool duplicate, string expected)
    {
        Assert.True(request.Begin(cap,"Q",null,0,Post));
        Assert.Null(request.Poll(Post,.1f,1,true,true,true,false,true,duplicate,after));
        Assert.Equal(expected,request.Poll(Post,.2f,1,true,false,false,true,true,duplicate,after));
    }

    [Theory]
    [InlineData(false,true,true)]
    [InlineData(true,false,true)]
    [InlineData(true,true,false)]
    public void MissingEdgeOrStillOpenDoesNotVerify(bool down, bool up, bool closed)
    {
        request.Begin('K',"Q",null,0,Post);
        request.Poll(Post,.1f,1,true,down,down,false,false,false,"Q");
        Assert.Equal("unverified",request.Poll(Post,2,1,true,false,false,up,closed,false,"K"));
        Assert.False(request.Busy);
        Assert.Equal(new[]{75,-75},messages);
    }

    [Fact]
    public void FailedPostsLostRowAndFocusResetOnlyRetryOwedUp()
    {
        foreach (char c in new[]{'\0','+','-',KeyGrid.Hide,KeyGrid.Done,KeyGrid.Clear,KeyGrid.Case})
            Assert.False(request.Begin(c,"Q",null,0,Post));
        Assert.Empty(messages);
        Assert.False(request.Begin('K',"Q",null,0,(vk,up)=>false));
        Assert.False(request.Busy);
        Assert.True(request.Begin('K',"Q",null,0,Post));
        request.Reset((vk,up)=>false);
        Assert.True(request.OwesUp);
        Assert.False(request.Begin('X',"Q",null,1,Post));
        request.Reset(Post);
        request.Reset(Post);
        Assert.Equal(new[]{75,-75},messages);
        request.Begin('K',"Q",null,2,Post);
        Assert.Equal("lost",request.Poll(Post,2.1f,1,false,true,true,false,true,false,"K"));
        Assert.False(request.OwesUp);
    }
}
