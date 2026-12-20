using System;
using System.Collections.Generic;
using MechanicusVr.Core;
using Xunit;

public class EyeTexturesTests
{
    [Fact]
    public void NativeBackingCanChangeWithoutAResize()
    {
        var log = new List<int>();
        var pair = new EyeTextures(p => log.Add(p.ToInt32()), p => log.Add(-p.ToInt32()));
        var gate = new FrameGate();
        pair.Set(gate,(IntPtr)1,(IntPtr)2);
        gate.Issue();
        Assert.Throws<InvalidOperationException>(()=>pair.Set(gate,(IntPtr)3,(IntPtr)4));
        Assert.Equal((IntPtr)1,pair.Left);
        gate.Reach();
        pair.Set(gate,(IntPtr)3,(IntPtr)4);
        pair.Set(gate,(IntPtr)3,(IntPtr)4);
        Assert.Equal(2,pair.Generation);
        pair.Set(gate,IntPtr.Zero,IntPtr.Zero);
        Assert.Equal(new[]{1,2,3,4,-1,-2,-3,-4},log);
    }

    [Fact]
    public void InvalidPairCannotDisplaceOrLeakAReference()
    {
        var log = new List<int>();
        var pair = new EyeTextures(p => {if (p.ToInt32()==4) throw new ArgumentException(); log.Add(p.ToInt32());},
            p => log.Add(-p.ToInt32()));
        var gate = new FrameGate();
        pair.Set(gate,(IntPtr)1,(IntPtr)2);
        Assert.Throws<InvalidOperationException>(()=>pair.Set(gate,(IntPtr)3,IntPtr.Zero));
        Assert.Throws<InvalidOperationException>(()=>pair.Set(gate,(IntPtr)3,(IntPtr)3));
        Assert.Throws<ArgumentException>(()=>pair.Set(gate,(IntPtr)3,(IntPtr)4));
        Assert.Equal((IntPtr)2,pair.Right);
        Assert.Equal(new[]{1,2,3,-3},log);
    }
}
