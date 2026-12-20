using System;
using System.IO;
using System.Text;
using MechanicusVr.Core;
using Xunit;

public class FrameTraceTests
{
    [Fact]
    public void RetireOnceAfterCallbackAndNeverReuseAPreviousEnded()
    {
        using var bytes = new MemoryStream();
        using var writer = new BinaryWriter(bytes);
        FrameTrace.Header(writer);
        int start = (int)bytes.Position;
        string[] names = Encoding.ASCII.GetString(bytes.ToArray()).TrimEnd().Split(' ');
        Assert.Equal("MECHVR1", names[0]);
        Assert.Equal("Ended", names[^1]);
        var trace = new FrameTrace();
        trace.Mark(Phase.Callback);
        Assert.False(trace.Finish(writer));
        trace.Start(100,2,10,20,30);
        trace.Set(Phase.PredictedDisplay,987654321012345L);
        trace.Set(Phase.Mode,1);
        trace.Set(Phase.PanelBefore,1);
        trace.Mark(Phase.PanelStart);
        trace.Mark(Phase.PanelDone);
        trace.Mark(Phase.LocateCall);
        trace.Set(Phase.PanelHit,1);
        trace.Set(Phase.ManagedBytes,5200000000L);
        trace.Mark(Phase.Ended);
        Assert.True(trace.Finish(writer));
        Assert.False(trace.Finish(writer));
        trace.Start(101,3,50,60,70);
        Assert.True(trace.Finish(writer));
        int stride = (names.Length - 1) * 8;
        Assert.Equal(start + 2*stride, bytes.Position);
        long Read(int row,string key) => BitConverter.ToInt64(bytes.ToArray(),
            start + row * stride + 8 * (Array.IndexOf(names,key) - 1));
        Assert.Equal(100,Read(0,"Frame"));
        Assert.Equal(101,Read(1,"Frame"));
        Assert.Equal(3,Read(1,"Window"));
        Assert.Equal(987654321012345L,Read(0,"PredictedDisplay"));
        Assert.True(Read(0,"Ended") >= Read(0,"Gate"));
        Assert.Equal(0,Read(1,"Ended"));
        Assert.Equal(0,Read(1,"Mode"));
        Assert.Equal(1,Read(0,"PanelBefore"));
        Assert.True(Read(0,"PanelStart") >= Read(0,"Gate"));
        Assert.True(Read(0,"PanelDone") >= Read(0,"PanelStart"));
        Assert.True(Read(0,"LocateCall") >= Read(0,"PanelDone"));
        Assert.Equal(1,Read(0,"PanelHit"));
        foreach (string marker in new[] { "PanelBefore", "PanelStart", "PanelDone", "PanelHit" })
            Assert.Equal(0,Read(1,marker));
        Assert.Equal(5200000000L,Read(0,"ManagedBytes"));
        Assert.Equal(0,Read(1,"ManagedBytes"));
        Assert.Equal(0,Read(1,"PredictedDisplay"));
    }

    [Theory]
    [InlineData(1,0)]
    [InlineData(2,0)]
    [InlineData(60,-1)]
    [InlineData(-1,-1)]
    public void PacedUntilStopped(int initial,int target)
    {
        var control = new DisplayPacing();
        Assert.Equal(initial,control.Next(false,initial,target));
        Assert.Equal(target,control.Next(true,initial,target));
        Assert.Equal(target,control.Next(true,target,target));
        Assert.Equal(initial,control.Next(false,target,target));
        Assert.Equal(target,control.Next(false,target,target));
    }

    [Fact]
    public void RestoreLatestPreferenceOrLeaveAnExternalChangeIntact()
    {
        var control = new DisplayPacing();
        Assert.Equal(0,control.Next(true,1,0));
        Assert.Equal(0,control.Next(true,2,0));
        Assert.Equal(2,control.Next(false,0,0));
        Assert.Equal(0,control.Next(true,1,0));
        Assert.Equal(3,control.Next(false,3,0));
        Assert.Equal(0,control.Next(false,0,0));
    }
}
