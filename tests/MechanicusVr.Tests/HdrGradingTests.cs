using System;
using System.Collections.Generic;
using MechanicusVr.Core;
using Xunit;

public class HdrGradingTests
{
    [Theory]
    [InlineData("Disabled", "CameraOnly")]
    [InlineData(null, "CameraOnly")]
    [InlineData("Other", "CameraOnly")]
    [InlineData("Grade", "NoLayer")]
    [InlineData("Grade", "Game")]
    public void OnlyExplicitCameraOnlyGradeIsEligible(string mode, string effects)
    {
        Assert.NotNull(HdrGrading.Gate(GameBuild.Steam14431362, mode, effects));
        Assert.NotNull(HdrGrading.Gate(GameBuild.Unknown, "Grade", "CameraOnly"));
        Assert.Null(HdrGrading.Gate(GameBuild.Steam14431362, "grade", "CameraOnly"));
    }

    [Fact]
    public void RejectsWrongStackAndStaleOrUnobservedFrames()
    {
        Assert.False(HdrGrading.PinnedStack(null));
        Assert.False(HdrGrading.PinnedStack("other"));
        Assert.True(HdrGrading.PinnedStack(HdrGrading.StackHash));
        Assert.False(HdrGrading.Fresh(-1, 0));
        Assert.False(HdrGrading.Fresh(5, 6));
        Assert.True(HdrGrading.Fresh(6, 6));
    }

    [Fact]
    public void MissingStaleOrLostTextureCannotReuseThePreviousGrade()
    {
        Assert.NotNull(HdrGrading.CheckTexture(false, false, false, false));
        Assert.NotNull(HdrGrading.CheckTexture(true, false, true, true));
        Assert.NotNull(HdrGrading.CheckTexture(true, true, false, true));
        Assert.NotNull(HdrGrading.CheckTexture(true, true, true, false));
        Assert.Null(HdrGrading.CheckTexture(true, true, true, true));
    }

    [Fact]
    public void RequiresNativeHdrCubeAndMatchingParameters()
    {
        const float scale = 1f / 33;
        Assert.Null(HdrGrading.CheckLut(33, 33, 33, scale, 32, 1));
        Assert.NotNull(HdrGrading.CheckLut(32, 33, 33, scale, 32, 1));
        Assert.NotNull(HdrGrading.CheckLut(33, 32, 33, scale, 32, 1));
        Assert.NotNull(HdrGrading.CheckLut(33, 33, 1, scale, 32, 1));
        Assert.NotNull(HdrGrading.CheckLut(32, 32, 32, 1f / 32, 31, 1));
        Assert.NotNull(HdrGrading.CheckLut(33, 33, 33, float.NaN, 32, 1));
        Assert.NotNull(HdrGrading.CheckLut(33, 33, 33, scale, 33, 1));
        foreach (float value in new[] { 0f, -1f, float.NaN, float.PositiveInfinity })
            Assert.NotNull(HdrGrading.CheckLut(33, 33, 33, scale, 32, value));
    }

    sealed class Pair : IHdrGradePair
    {
        public readonly List<int> Calls = new List<int>();
        public int FailAt;
        public bool Throw;

        public string Prepare() => Step(-1);
        public string GradeEye(int eye) => Step(eye);

        string Step(int step)
        {
            Calls.Add(step);
            if (step != FailAt) return null;
            if (Throw) throw new InvalidOperationException("lost target");
            return "missing resource";
        }
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    public void AFailureRejectsTheWholePairAndTheNextPairStartsFresh(int step)
    {
        foreach (bool throws in new[] { false, true })
        {
            var pair = new Pair { FailAt = step, Throw = throws };
            Assert.Contains(throws ? "lost target" : "missing resource", HdrGrading.TryPair(pair));
            Assert.Equal(step + 2, pair.Calls.Count);
            pair.Calls.Clear();
            pair.FailAt = 2;
            Assert.Null(HdrGrading.TryPair(pair));
            Assert.Equal(new[] { -1, 0, 1 }, pair.Calls);
        }
    }
}
