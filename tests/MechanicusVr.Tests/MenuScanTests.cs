using System.Collections.Generic;
using MechanicusVr.Core;
using Xunit;

public class MenuScanTests
{
    const string Ark = "GameContextArkMission:panel";
    const string Menu = "GameContextMainMenu:panel";
    readonly List<(int,bool)> edges = new();
    readonly MenuScan scan;
    bool fail;
    public MenuScanTests() => scan = new MenuScan((key,down) => { edges.Add((key,down)); return !fail; });

    [Theory]
    [InlineData(Ark)]
    [InlineData(Menu)]
    public void OneNativeHoldOnScreen(string context)
    {
        scan.Update(context,true,true,32);
        scan.Update(context,false,true,32);
        scan.Update(context,false,false,32);
        scan.Reset();
        Assert.Equal(new[] {(32,true),(32,false)},edges);
    }

    [Theory]
    [InlineData("GameContextArkMission GameContextArkPauseMenu:panel")]
    [InlineData("GameContextArkMission GameContextSaveGame:panel")]
    [InlineData("GameContextMainMenu GameContextSettings:panel")]
    [InlineData("GameContextBattleControlMe:table")]
    [InlineData("GameContextArkCohortCustomize:panel")]
    public void BlockOverlaysAndHeldThroughReturn(string context)
    {
        scan.Update(context,true,true,32);
        scan.Update(Ark,false,true,32);
        scan.Update(Ark,true,true,0);
        Assert.Empty(edges);
        scan.Update(Ark,true,true,32);
        scan.Update(context,false,true,32);
        scan.Update(Ark,false,true,32);
        Assert.Equal(new[] {(32,true),(32,false)},edges);
    }

    [Fact]
    public void ReleaseOriginalKeyOnRebindAndRetryFailedRelease()
    {
        scan.Update(Menu,true,true,65);
        fail = true;
        scan.Update(Menu,false,true,66);
        fail = false;
        scan.Update(Menu,false,true,66);
        scan.Update(Menu,false,true,66);
        scan.Update(Menu,true,true,66);
        scan.Reset();
        Assert.Equal(new[] {(65,true),(65,false),(65,false),(66,true),(66,false)},edges);
    }
}
