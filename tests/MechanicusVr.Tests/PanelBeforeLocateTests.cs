using MechanicusVr.Core;
using Xunit;

public class PanelBeforeLocateTests
{
    readonly PanelBeforeLocate trial = new PanelBeforeLocate();

    [Theory]
    [InlineData(true,false,false,true)]
    [InlineData(true,true,true,true)]
    [InlineData(true,true,false,false)]
    [InlineData(false,true,true,false)]
    [InlineData(false,false,false,false)]
    public void RequireRuntimeTrackingEvenWhenUsingTestHands(bool tracked, bool scripted, bool hands, bool expected)
    {
        trial.Finish(PanelBeforeLocate.Tracked(tracked,scripted,hands));
        Assert.Equal(expected,trial.CanStart(true,true,true));
    }

    [Fact]
    public void OnlyAfterConfirmedPanelAndWhenNextFrameWillRenderOne()
    {
        Assert.False(trial.CanStart(true, true, true));
        trial.Finish(true);
        Assert.False(trial.CanStart(false, true, true));
        Assert.False(trial.CanStart(true, false, true));
        Assert.False(trial.CanStart(true, true, false));
        Assert.True(trial.CanStart(true, true, true));
        trial.Finish(false);
        Assert.False(trial.CanStart(true, true, true));
    }

    [Fact]
    public void LeavingOverviewOrEnteringBattleDoesNotSpeculate()
    {
        trial.Finish(true);
        const string battle = "GameContextBattleControlMe";
        bool Ready(bool overview, string context) => trial.CanStart(true, true,
            !PanelBeforeLocate.WantsTable(overview, context, false, ""));
        Assert.True(Ready(true, battle));
        Assert.False(Ready(false, battle));
        Assert.True(Ready(false, battle + "Dialog"));
        Assert.True(Ready(false, "GameContextArkGlobal"));
        Assert.True(PanelBeforeLocate.WantsTable(false, "", true, Surface.Battle));
        Assert.False(PanelBeforeLocate.WantsTable(false, battle, false, "other"));
    }

    void Captured()
    {
        trial.Finish(true);
        trial.Captured(81, 1280, 720, "RGBA32", PanelFormat.RGBA32);
    }

    bool Consume() => trial.Consume(81, 1280, 720, "RGBA32", PanelFormat.RGBA32, true);

    [Fact]
    public void OneUseOnlyAndDrawFallbackRevokesHit()
    {
        Captured();
        Assert.True(Consume());
        Assert.True(trial.Hit);
        Assert.False(Consume());
        Captured();
        Assert.True(Consume());
        trial.Discard();
        Assert.False(trial.Hit);
        Assert.False(Consume());
    }

    [Theory]
    [InlineData(82,1280,720,"RGBA32",true,true)]
    [InlineData(81,1281,720,"RGBA32",true,true)]
    [InlineData(81,1280,721,"RGBA32",true,true)]
    [InlineData(81,1280,720,"BGRA32",true,true)]
    [InlineData(81,1280,720,"RGBA32",false,true)]
    [InlineData(81,1280,720,"RGBA32",true,false)]
    public void MismatchDiscardsEvenIfStateChangesBack(int frame, int w, int h,
        string method, bool sameFormat, bool validTexture)
    {
        Captured();
        Assert.False(trial.Consume(frame, w, h, method,
            sameFormat ? PanelFormat.RGBA32 : PanelFormat.ReadPixels, validTexture));
        Assert.False(trial.Hit);
        Assert.False(Consume());
    }

    [Fact]
    public void SkippedDrawAndRestartCannotReuseEvenWithSameUnityFrame()
    {
        Captured();
        trial.Finish(false);
        Assert.False(Consume());
        Assert.False(trial.CanStart(true, true, true));
        Captured();
        trial.Finish(true);
        Assert.True(trial.CanStart(true, true, true));
        Assert.False(Consume());
    }

    sealed class Reader : IPanelReader
    {
        public int Reads, Validations;
        public void Original() => Reads++;
        public string Candidate(PanelFormat format, bool validate)
        {
            if (validate) Validations++;
            Reads++;
            return null;
        }
    }

    [Fact]
    public void ReadOnceOnHitAndRevalidateOnMethodChange()
    {
        var path = new PanelReadback();
        var reader = new Reader();
        void Frame(int frame, string afterLocate)
        {
            const string method = "RGBA32";
            if (trial.CanStart(true, true, true))
            {
                path.Capture(reader, method, 640, 360);
                trial.Captured(frame, 640, 360, path.Request, path.Effective);
            }
            if (!trial.Consume(frame, 640, 360, afterLocate, path.Effective, true))
                path.Capture(reader, afterLocate, 640, 360);
            trial.Finish(true);
        }
        Frame(70, "RGBA32");
        Assert.Equal(1, reader.Reads);
        Frame(71, "RGBA32");
        Assert.Equal(2, reader.Reads);
        Assert.Equal(1, reader.Validations);
        Frame(72, "BGRA32");
        Assert.Equal(4, reader.Reads);
        Assert.Equal(2, reader.Validations);
        Assert.Equal(PanelFormat.BGRA32, path.Effective);
    }

    [Fact]
    public void ValidatedFallbackRetainsTheRequestAndActualFormat()
    {
        trial.Finish(true);
        trial.Captured(12, 640, 360, "BGRA32", PanelFormat.ReadPixels);
        Assert.True(trial.Consume(12, 640, 360, " BGRA32 ", PanelFormat.ReadPixels, true));
        trial.Finish(true);
        Assert.False(trial.Hit);
    }
}
