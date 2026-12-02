using Transom.Core.Caching;

namespace Transom.Core.Tests.Caching;

public class LruCacheIndexTests
{
    private static readonly DateTimeOffset T0 = new(2026, 9, 27, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Touch_TracksTotalBytes_AndReplacesAnEntrysSize()
    {
        var index = new LruCacheIndex();
        index.Touch("a", 100, T0);
        index.Touch("b", 50, T0);
        index.Touch("a", 30, T0.AddMinutes(1));

        Assert.Equal(80, index.TotalBytes);
        Assert.Equal(2, index.Count);
    }

    [Fact]
    public void EvictToFit_RemovesLeastRecentlyUsedFirst_UntilUnderCapacity()
    {
        var index = new LruCacheIndex();
        index.Touch("old", 100, T0);
        index.Touch("middle", 100, T0.AddMinutes(1));
        index.Touch("new", 100, T0.AddMinutes(2));
        index.Touch("old", 100, T0.AddMinutes(3));

        var evicted = index.EvictToFit(capacityBytes: 150);

        Assert.Equal(new[] { "middle", "new" }, evicted);
        Assert.Equal(100, index.TotalBytes);
    }

    [Fact]
    public void EvictToFit_UnderCapacity_EvictsNothing()
    {
        var index = new LruCacheIndex();
        index.Touch("a", 100, T0);

        Assert.Empty(index.EvictToFit(capacityBytes: 100));
    }

    [Fact]
    public void Remove_ForgetsTheEntry()
    {
        var index = new LruCacheIndex();
        index.Touch("a", 100, T0);

        index.Remove("a");
        index.Remove("missing");

        Assert.Equal(0, index.TotalBytes);
        Assert.Equal(0, index.Count);
    }
}