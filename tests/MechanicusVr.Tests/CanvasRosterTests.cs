using MechanicusVr.Core;
using Xunit;

public class CanvasRosterTests
{
    sealed class Item
    {
        public Item Parent;
        public bool Inactive;
    }

    static CanvasRoster<Item> Make() => new CanvasRoster<Item>(c =>
        c == null || c.Inactive ? null : c.Parent ?? c);

    [Fact]
    public void CombinesNestedOwnersAndStillActiveSceneRootsOnce()
    {
        var r = Make();
        Item anchor = new Item(), extra = new Item(), retired = new Item { Inactive=true };
        r.Add(new Item { Parent=anchor });
        r.Add(anchor);
        r.Add(null);
        Assert.True(r.Complete(anchor,new[]{anchor,extra,retired},new[]{extra,anchor}));
        Assert.Equal(new[]{anchor,extra}, r.Live);
    }

    [Fact]
    public void TutorialLivesOnAnotherRootAndAmbiguousTransitionsStayNative()
    {
        Item battle = new Item(), loading = new Item(), tutorial = new Item(), incoming = new Item();
        var roots = new[] { battle, loading, tutorial, incoming };
        Assert.Same(tutorial, CanvasRoster<Item>.Unique(roots, r => r == tutorial));
        Assert.Null(CanvasRoster<Item>.Unique(roots, r => r == tutorial || r == incoming));
        Assert.Null(CanvasRoster<Item>.Unique(roots, r => false));
    }

    [Fact]
    public void CannotBorrowTheAnchorFromAnOldScan()
    {
        var r = Make();
        var anchor = new Item();
        r.Add(anchor);
        Assert.False(r.Complete(anchor,null,null));
        r.Clear();
        Assert.False(r.Complete(anchor,new[]{anchor},null));
    }

    [Fact]
    public void AuditDetectsNewUnregisteredRootAndHandlesRetirement()
    {
        var r = Make();
        Item anchor = new Item(), fresh = new Item();
        r.Add(anchor);
        Assert.False(r.Complete(anchor,new[]{anchor},new[]{anchor,fresh}));
        r.Add(fresh);
        Assert.True(r.Complete(anchor,new[]{anchor},new[]{anchor,fresh}));
        fresh.Inactive = true;
        r.Clear();
        r.Add(anchor);
        Assert.True(r.Complete(anchor,new[]{anchor,fresh},new[]{anchor}));
        Assert.Single(r.Live);
    }
}
