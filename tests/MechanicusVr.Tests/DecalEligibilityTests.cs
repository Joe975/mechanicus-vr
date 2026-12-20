using System;
using MechanicusVr.Core;
using Xunit;

public class DecalEligibilityTests
{
    const int Build = GameBuild.Steam14431362;

    sealed class FakeEye : IDecalEye<string>
    {
        public bool IsSource { get; set; }
        public bool FailRender, FailActivation;
        public bool EnabledDuring;
        public string TypeDuring;
        public int Draws, Writes;
        bool enabled;
        string type;

        public FakeEye(bool enabled = false, string type = "Game")
        {
            this.enabled = enabled;
            this.type = type;
        }

        public bool Enabled
        {
            get => enabled;
            set
            {
                Writes++;
                enabled = value;
                if (value && FailActivation) throw new InvalidOperationException("activation");
            }
        }

        public string Type
        {
            get => type;
            set { Writes++; type = value; }
        }

        public void Draw()
        {
            Draws++;
            EnabledDuring = enabled;
            TypeDuring = type;
            if (FailRender) throw new InvalidOperationException("draw");
        }
    }

    static void Draw(FakeEye eye, string requested, int build = Build) =>
        DecalEligibility.Render(eye, "Preview", DecalEligibility.Resolve(build, requested));

    [Fact]
    public void ActiveMakesTheDisabledGameEyeEligibleOnlyDuringDraw()
    {
        var eye = new FakeEye();
        Draw(eye, "Disabled");
        Assert.False(eye.EnabledDuring); // Reproduces the skipped decal callback.
        Assert.Equal(0, eye.Writes);
        Draw(eye, "Active");
        Assert.True(eye.EnabledDuring);
        Assert.Equal("Game", eye.TypeDuring);
        Assert.False(eye.Enabled);
        Assert.Equal(2, eye.Draws);
        Assert.Equal(2, eye.Writes);
        Draw(eye, "Disabled");
        Assert.False(eye.EnabledDuring);
        Assert.Equal(2, eye.Writes);
    }

    [Fact]
    public void PreviewChangesOnlyTypeAndRestoresTheActualPriorType()
    {
        var eye = new FakeEye(type: "Reflection");
        Draw(eye, "preview");
        Assert.False(eye.EnabledDuring);
        Assert.Equal("Preview", eye.TypeDuring);
        Assert.Equal("Reflection", eye.Type);
        Assert.Equal(1, eye.Draws);
        Assert.Equal(2, eye.Writes);
    }

    [Theory]
    [InlineData("Active")]
    [InlineData("Preview")]
    [InlineData("Disabled")]
    public void DrawFailurePropagatesOnceAfterRestoration(string mode)
    {
        var eye = new FakeEye { FailRender = true };
        Assert.Equal("draw", Assert.Throws<InvalidOperationException>(() => Draw(eye, mode)).Message);
        Assert.False(eye.Enabled);
        Assert.Equal("Game", eye.Type);
        Assert.Equal(1, eye.Draws);
    }

    [Fact]
    public void ActivationFailureDoesNotLeaveAnEyeScheduled()
    {
        var eye = new FakeEye { FailActivation = true };
        Assert.Throws<InvalidOperationException>(() => Draw(eye, "Active"));
        Assert.False(eye.Enabled);
        Assert.Equal(0, eye.Draws);
    }

    [Fact]
    public void NeverDrawOrWriteTheSourceEvenIfAliased()
    {
        var eye = new FakeEye { IsSource = true };
        Assert.Throws<ArgumentException>(() => Draw(eye, "Active"));
        Assert.Equal(0, eye.Writes);
        Assert.Equal(0, eye.Draws);
    }

    [Theory]
    [InlineData(GameBuild.Unknown, "Active")]
    [InlineData(17, "Preview")]
    [InlineData(Build, "invalid")]
    [InlineData(Build, null)]
    public void UnsupportedSettingsPreserveBaseline(int build, string mode)
    {
        var eye = new FakeEye();
        Draw(eye, mode, build);
        Assert.False(eye.EnabledDuring);
        Assert.Equal("Game", eye.TypeDuring);
        Assert.Equal(0, eye.Writes);
        Assert.Equal(1, eye.Draws);
    }

    [Fact]
    public void AlreadyEnabledStaysEnabled()
    {
        var eye = new FakeEye(true);
        Draw(eye, "Active");
        Assert.True(eye.EnabledDuring);
        Assert.True(eye.Enabled);
        Assert.Equal(0, eye.Writes);
    }
}
