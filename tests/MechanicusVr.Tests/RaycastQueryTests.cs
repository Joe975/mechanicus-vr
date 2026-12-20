using System;
using System.Collections.Generic;
using MechanicusVr.Core;
using Xunit;

public class RaycastQueryTests
{
    class Pointer
    {
        public bool Used, HasPress;
        public float X, Y;
    }

    class Raycaster : RaycastQuery<object, Pointer, string>
    {
        public int Created, Queries;
        public Pointer Last;
        public string Target;
        public Action<Pointer> During;

        protected override Pointer Create(object system)
        {
            Created++;
            return new Pointer();
        }

        protected override bool TryReset(Pointer data)
        {
            if (data.HasPress) return false;
            data.Used = false;
            return true;
        }

        protected override void Cast(object system, Pointer data, float x, float y, List<string> hits)
        {
            Queries++;
            Assert.Empty(hits);
            Assert.False(data.Used);
            Assert.False(data.HasPress);
            data.X = x;
            data.Y = y;
            Last = data;
            if (Target != null) hits.Add(Target);
            data.Used = true;
            var callback = During;
            During = null;
            callback?.Invoke(data);
        }
    }

    readonly object system = new object();
    readonly Raycaster rays = new Raycaster();

    [Fact]
    public void OppositeHandAndContextChangesAlwaysQueryEvenAtTheSamePixel()
    {
        rays.Target = "menu";
        Assert.Equal("menu", Assert.Single(rays.Query(system, 40, 60, true)));
        var left = rays.Last;
        rays.Target = "slot";
        Assert.Equal("slot", Assert.Single(rays.Query(system, 710.5f, 280.5f, true)));
        Assert.Same(left, rays.Last);
        Assert.Equal(710.5f, rays.Last.X);
        Assert.Equal(280.5f, rays.Last.Y);
        rays.Target = null;
        Assert.Empty(rays.Query(system, 710.5f, 280.5f, true));
        Assert.Equal(3, rays.Queries);
        Assert.Equal(1, rays.Created);
    }

    [Fact]
    public void NewSystemResetAndLiveSwitchDiscardPriorData()
    {
        var other = new object();
        rays.Query(system, 0, 0, true);
        rays.Query(other, 0, 0, true);
        rays.Query(other, 0, 0, true);
        Assert.Equal(2, rays.Created);
        rays.Query(other, 0, 0, false);
        rays.Query(other, 0, 0, false);
        rays.Query(other, 0, 0, true);
        Assert.Equal(5, rays.Created);
        rays.Clear();
        rays.Query(other, 0, 0, true);
        Assert.Equal(6, rays.Created);
    }

    [Fact]
    public void UnsafeStateUsesFreshDataAndAThrowingRaycasterIsNeverRetried()
    {
        rays.Query(system, 1, 2, true);
        rays.Last.HasPress = true;
        rays.Query(system, 1, 2, true);
        Assert.Equal(2, rays.Created);
        rays.During = _ => throw new InvalidOperationException();
        Assert.Throws<InvalidOperationException>(() => rays.Query(system, 3, 4, true));
        rays.Query(system, 1, 2, true);
        Assert.Equal(4, rays.Queries);
        Assert.Equal(3, rays.Created);
    }

    [Fact]
    public void NestedQueryCannotOverwriteOuterPointerOrResults()
    {
        rays.Target = "outer";
        rays.During = outer =>
        {
            rays.Target = "nested";
            Assert.Equal("nested", Assert.Single(rays.Query(system, 5, 6, true)));
            Assert.NotSame(outer, rays.Last);
            Assert.Equal(1, outer.X);
        };
        Assert.Equal("outer", Assert.Single(rays.Query(system, 1, 2, true)));
        rays.Query(system, 0, 0, true);
        Assert.Equal(2, rays.Created);
    }
}
