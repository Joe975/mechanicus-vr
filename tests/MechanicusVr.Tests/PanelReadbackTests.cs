using System;
using MechanicusVr.Core;
using Xunit;

public class PanelReadbackTests
{
    sealed class Reader : IPanelReader
    {
        public int Baselines, Trials, Validations;
        public string Refusal;
        public bool Throw;
        public string Candidate(PanelFormat format, bool validate)
        {
            Trials++;
            if (validate) Validations++;
            if (Throw) throw new InvalidOperationException("upload");
            return Refusal;
        }
        public void Original() => Baselines++;
    }

    readonly PanelReadback path = new PanelReadback();
    readonly Reader reader = new Reader();

    void Capture(string setting = "ReadPixels", int w = 1280, int h = 720) =>
        path.Capture(reader, setting, w, h);

    [Theory]
    [InlineData("ReadPixels", false)]
    [InlineData(" readpixels ", false)]
    [InlineData("GPU", true)]
    [InlineData("32", true)]
    [InlineData(null, true)]
    public void DefaultAndUnknownNeverTryGpuOrNewFormats(string setting, bool refused)
    {
        Capture(setting);
        Assert.True(path.Changed);
        Assert.Equal(refused, path.Refusal != null);
        Capture(setting);
        Assert.False(path.Changed);
        Assert.Equal(0, reader.Trials);
        Assert.Equal(2, reader.Baselines);
    }

    [Fact]
    public void ReadANewFrameEachTimeValidateAgainAfterSwitchResizeOrTable()
    {
        Capture(" rgba32 ");
        Assert.Equal(PanelFormat.RGBA32, path.Effective);
        Capture(" rgba32 ");
        Assert.False(path.Changed);
        Assert.Equal(1, reader.Validations);
        Capture("BGRA32");
        Assert.Equal(PanelFormat.BGRA32, path.Effective);
        Capture("BGRA32", 1920);
        Capture("BGRA32", 1920, 1080);
        path.Reset();
        Capture("BGRA32", 1920, 1080);
        Assert.Equal(6, reader.Trials);
        Assert.Equal(5, reader.Validations);
        Assert.Equal(0, reader.Baselines);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RefusalOrExceptionUsesOriginalImmediatelyThenLatches(bool failure)
    {
        Capture("RGBA32");
        reader.Throw = failure;
        reader.Refusal = "opaque probe";
        Capture("RGBA32");
        Assert.True(path.Changed);
        Assert.NotNull(path.Refusal);
        Assert.Equal(PanelFormat.ReadPixels, path.Effective);
        Assert.Equal(1, reader.Baselines);
        reader.Refusal = null;
        reader.Throw = false;
        Capture("RGBA32");
        Assert.False(path.Changed);
        Assert.Equal(2, reader.Baselines);
        Assert.Equal(2, reader.Trials);
        Capture();
        Capture("RGBA32");
        Assert.Null(path.Refusal);
        Assert.Equal(PanelFormat.RGBA32, path.Effective);
        Assert.Equal(2, reader.Validations);
    }

    [Fact]
    public void DrawPassFailureUsesSameFrameBaselineForBothEyesAndRevalidatesOnReturn()
    {
        Capture("RGBA32");
        path.Fallback(reader, "lost material");
        Assert.Equal(1, reader.Baselines);
        Assert.Equal(PanelFormat.ReadPixels, path.Effective);
        Capture("RGBA32");
        Assert.Equal(2, reader.Baselines);
        Assert.Equal(1, reader.Trials);
        path.Reset();
        Capture("RGBA32");
        Assert.Equal(PanelFormat.RGBA32, path.Effective);
        Assert.Equal(2, reader.Validations);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RejectSwappedChannelsRowsDimensionsAndTransparency(bool blueFirst)
    {
        var format = blueFirst ? PanelFormat.BGRA32 : PanelFormat.RGBA32;
        var other = blueFirst ? PanelFormat.RGBA32 : PanelFormat.BGRA32;
        var rgb = new byte[] { 255,0,0, 0,255,0, 0,0,255, 255,255,255 };
        var pixels = PanelReadback.Pattern(format);
        Assert.True(PanelReadback.Opaque(rgb));
        Assert.False(PanelReadback.Matches(rgb, new byte[16], format, 2, 2));
        Assert.True(PanelReadback.Matches(rgb, pixels, format, 2, 2));
        Assert.False(PanelReadback.Matches(rgb, pixels, other, 2, 2));
        Assert.False(PanelReadback.Matches(rgb, pixels, format, 3, 2));
        Assert.False(PanelReadback.Matches(rgb, pixels, format, 0, 2));
        var inverted = new byte[16];
        Array.Copy(pixels, 0, inverted, 8, 8);
        Array.Copy(pixels, 8, inverted, 0, 8);
        Assert.False(PanelReadback.Matches(rgb, inverted, format, 2, 2));
        rgb[0] = 0;
        Assert.False(PanelReadback.Opaque(rgb));
        rgb[0] = 255;
        rgb[4] = 127;
        Assert.False(PanelReadback.Opaque(rgb));
    }
}
