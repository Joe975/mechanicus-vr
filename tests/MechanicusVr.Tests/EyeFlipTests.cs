using System;
using System.Collections.Generic;
using MechanicusVr.Core;
using Xunit;

public class EyeFlipTests
{
    sealed class Targets : IFlipTargets
    {
        public int Draws;
        public string Refusal;
        public bool Throw;
        public IntPtr Left = (IntPtr)3, Right = (IntPtr)4;
        public float ScaleY, OffsetY;
        public string BlitPair(int width, int height, float scaleY, float offsetY)
        {
            Draws++;
            ScaleY = scaleY;
            OffsetY = offsetY;
            if (Throw) throw new InvalidOperationException("second eye failed");
            return Refusal;
        }
        public IntPtr Native(int eye, bool flipped) =>
            flipped ? (eye == 0 ? Left : Right) : (IntPtr)(eye + 1);
    }

    readonly FrameGate gate = new FrameGate();
    readonly EyeFlip flip = new EyeFlip();
    readonly Targets targets = new Targets();
    readonly List<int> refs = new List<int>();
    readonly EyeTextures pair;

    public EyeFlipTests() => pair = new EyeTextures(p => refs.Add(p.ToInt32()), p => refs.Add(-p.ToInt32()));

    bool Rows(string value, int height = 1501) => flip.Prepare(value, 1600, height, gate, pair, targets);

    [Theory]
    [InlineData("Rows", true, "Rows", false)]
    [InlineData(" rows ", true, "Rows", false)]
    [InlineData(" NONE ", false, "None", false)]
    [InlineData("none!", true, "Rows", true)]
    [InlineData(null, true, "Rows", true)]
    public void OriginalModesAndUnknownValuesUseUnmodifiedEyes(string request, bool rows, string effective, bool refused)
    {
        Assert.Equal(rows, Rows(request));
        Assert.True(flip.Changed);
        Assert.Equal(effective, flip.Effective);
        Assert.Equal(refused, flip.Reason != null);
        Assert.Equal(rows, Rows(request));
        Assert.False(flip.Changed);
        Assert.Equal(0, targets.Draws);
        Assert.Equal(new[] { 1, 2 }, refs);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(1501)]
    [InlineData(2240)]
    public void BlitMapsEveryTexelCentreToTheSameRowAsCopyFlippedRows(int height)
    {
        Assert.False(Rows(" bLiT ", height));
        Assert.Equal("Blit", flip.Effective);
        Assert.Null(flip.Reason);
        for (int y = 0; y < height; y++)
        {
            double uv = (y + .5) / height;
            double sample = (targets.ScaleY * uv + targets.OffsetY) * height;
            Assert.Equal(height - y - .5, sample, 8);
        }
    }

    [Fact]
    public void LiveSwitchRetainsOnlyTheSelectedPairAfterTheGate()
    {
        Assert.True(Rows("Rows"));
        gate.Issue();
        Assert.Throws<InvalidOperationException>(() => Rows("Blit"));
        Assert.Equal(0, targets.Draws);
        gate.Reach();
        Assert.False(Rows("Blit"));
        Assert.True(flip.Changed);
        Assert.False(Rows("Blit"));
        Assert.False(flip.Changed);
        Assert.Equal(2, targets.Draws);
        targets.Right = (IntPtr)5;
        Assert.False(Rows("Blit"));
        Assert.Equal(3, pair.Generation);
        gate.Issue();
        Assert.Throws<InvalidOperationException>(() => Rows("None"));
        gate.Reach();
        Assert.False(Rows("None"));
        Assert.True(Rows("Rows"));
        Assert.Equal(new[] { 1, 2, 3, 4, -1, -2, 3, 5, -3, -4, 1, 2, -3, -5 }, refs);
    }

    [Theory]
    [InlineData("refusal")]
    [InlineData("exception")]
    [InlineData("missing")]
    [InlineData("alias")]
    public void FailureRevertsBothEyesImmediatelyAndLatchesUntilSwitched(string fault)
    {
        Assert.False(Rows("Blit"));
        if (fault == "refusal") targets.Refusal = "bad format";
        if (fault == "exception") targets.Throw = true;
        if (fault == "missing") targets.Right = IntPtr.Zero;
        if (fault == "alias") targets.Right = targets.Left;
        Assert.True(Rows("Blit"));
        Assert.True(flip.Changed);
        Assert.Equal("Rows", flip.Effective);
        Assert.NotNull(flip.Reason);
        Assert.Equal((IntPtr)1, pair.Left);
        Assert.Equal((IntPtr)2, pair.Right);
        targets.Refusal = null;
        targets.Throw = false;
        targets.Right = (IntPtr)4;
        Assert.True(Rows("Blit"));
        Assert.False(flip.Changed);
        Assert.Equal(2, targets.Draws);
        Assert.True(Rows("Rows"));
        Assert.False(Rows("Blit"));
        Assert.Null(flip.Reason);
    }

    [Fact]
    public void FailedRightRetainReleasesLeftAndReusesTheOriginalPair()
    {
        var native = new EyeTextures(p =>
        {
            if (p == (IntPtr)4) throw new InvalidOperationException("retain failed");
            refs.Add(p.ToInt32());
        }, p => refs.Add(-p.ToInt32()));
        Assert.False(flip.Prepare("None", 1600, 1501, gate, native, targets));
        Assert.True(flip.Prepare("Blit", 1600, 1501, gate, native, targets));
        Assert.Equal("Rows", flip.Effective);
        Assert.Contains("retain failed", flip.Reason);
        Assert.Equal(1, native.Generation);
        Assert.Equal((IntPtr)1, native.Left);
        Assert.Equal((IntPtr)2, native.Right);
        native.Set(gate, IntPtr.Zero, IntPtr.Zero);
        Assert.Equal(new[] { 1, 2, 3, -3, -1, -2 }, refs);
    }

    [Fact]
    public void ResizeAndSessionRestartAllowRetry()
    {
        targets.Refusal = "allocation";
        Assert.True(Rows("Blit"));
        Assert.True(Rows("Blit", 1234));
        flip.Reset();
        targets.Refusal = null;
        Assert.False(Rows("Blit", 1234));
        Assert.Equal(3, targets.Draws);
    }

    [Fact]
    public void CopyResourceRequiresExactSrgbSingleSampleLayout()
    {
        bool Ok(int w = 1123, int h = 987, bool rgba = true, bool srgb = true, int aa = 1, bool mip = false) =>
            EyeFlip.Compatible(1123, 987, w, h, rgba, srgb, aa, mip);
        Assert.True(Ok());
        Assert.False(Ok(w: 1124));
        Assert.False(Ok(h: 986));
        Assert.False(Ok(rgba: false));
        Assert.False(Ok(srgb: false));
        Assert.False(Ok(aa: 4));
        Assert.False(Ok(mip: true));
    }
}
