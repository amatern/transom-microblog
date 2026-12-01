using Transom.Core.Models;
using Transom.Core.Timeline;

namespace Transom.Core.Tests.Timeline;

public class TimelineBufferTests
{
    private static TimelineItem Item(int id)
        => new(id.ToString(), $"https://example.blog/{id}", $"<p>{id}</p>", null, new TimelineAuthor("A", "a", null, null));

    private static TimelinePage Page(params int[] ids) => new(ids.Select(Item).ToList());

    private static TimelinePage FullPage(int newest, int count = PageRequest.DefaultCount)
        => Page(Enumerable.Range(0, count).Select(i => newest - i).ToArray());

    private static string[] Ids(IEnumerable<TimelineItem> items) => items.Select(i => i.Id).ToArray();

    [Fact]
    public void Reset_KeepsServerOrder_AndDropsDuplicates()
    {
        var buffer = new TimelineBuffer();

        buffer.Reset(Page(3, 2, 2, 1));

        Assert.Equal(new[] { "3", "2", "1" }, Ids(buffer.Items));
        Assert.True(buffer.HasLoaded);
        Assert.False(buffer.ReachedEnd);
        Assert.Equal("1", buffer.OldestId);
        Assert.Equal("3", buffer.NewestId);
    }

    [Fact]
    public void Reset_EmptyPage_IsLoadedAndAtTheEnd()
    {
        var buffer = new TimelineBuffer();

        buffer.Reset(Page());

        Assert.True(buffer.HasLoaded);
        Assert.True(buffer.ReachedEnd);
        Assert.Null(buffer.OldestId);
        Assert.Null(buffer.NewestId);
    }

    // Review Focus #1: overlapping pages must not duplicate posts.
    [Fact]
    public void AppendOlder_OverlappingPage_AddsOnlyUnseenItems()
    {
        var buffer = new TimelineBuffer();
        buffer.Reset(Page(5, 4, 3));

        var added = buffer.AppendOlder(Page(3, 2, 1));

        Assert.Equal(new[] { "2", "1" }, Ids(added));
        Assert.Equal(new[] { "5", "4", "3", "2", "1" }, Ids(buffer.Items));
        Assert.Equal("1", buffer.OldestId);
        Assert.False(buffer.ReachedEnd);
    }

    // Review Focus #1: end of feed.
    [Fact]
    public void AppendOlder_EmptyPage_ReachesEnd()
    {
        var buffer = new TimelineBuffer();
        buffer.Reset(Page(2, 1));

        buffer.AppendOlder(Page());

        Assert.True(buffer.ReachedEnd);
    }

    // Review Focus #1: a server that ignores before_id and repeats a page would otherwise make
    // infinite scroll request the same page forever.
    [Fact]
    public void AppendOlder_AllDuplicates_ReachesEnd()
    {
        var buffer = new TimelineBuffer();
        buffer.Reset(Page(3, 2, 1));

        var added = buffer.AppendOlder(Page(3, 2, 1));

        Assert.Empty(added);
        Assert.True(buffer.ReachedEnd);
    }

    // Review Focus #2: new posts never land in Items on their own.
    [Fact]
    public void AddNewer_GoesToPending_NotItems()
    {
        var buffer = new TimelineBuffer();
        buffer.Reset(Page(3, 2, 1));

        var added = buffer.AddNewer(Page(5, 4), requestedCount: 40);

        Assert.Equal(2, added);
        Assert.Equal(new[] { "3", "2", "1" }, Ids(buffer.Items));
        Assert.Equal(new[] { "5", "4" }, Ids(buffer.Pending));
        Assert.Equal("5", buffer.NewestId);
        Assert.False(buffer.PendingHasGap);
    }

    // Review Focus #3: the pill count must not double-count a post two polls both returned.
    [Fact]
    public void AddNewer_Repeated_AccumulatesWithoutDuplicates()
    {
        var buffer = new TimelineBuffer();
        buffer.Reset(Page(3, 2, 1));
        buffer.AddNewer(Page(5, 4), requestedCount: 40);

        var added = buffer.AddNewer(Page(6, 5), requestedCount: 40);

        Assert.Equal(1, added);
        Assert.Equal(new[] { "6", "5", "4" }, Ids(buffer.Pending));
    }

    [Fact]
    public void AddNewer_FullPage_FlagsAPossibleGap()
    {
        var buffer = new TimelineBuffer();
        buffer.Reset(Page(3, 2, 1));

        buffer.AddNewer(FullPage(newest: 100), requestedCount: PageRequest.DefaultCount);

        Assert.True(buffer.PendingHasGap);
    }

    [Fact]
    public void AddNewer_IdsAlreadyInItems_AreSkipped()
    {
        var buffer = new TimelineBuffer();
        buffer.Reset(Page(3, 2, 1));

        var added = buffer.AddNewer(Page(4, 3, 2), requestedCount: 40);

        Assert.Equal(1, added);
        Assert.Equal(new[] { "4" }, Ids(buffer.Pending));
        Assert.Equal(new[] { "3", "2", "1" }, Ids(buffer.Items));
    }

    // A server that ignores since_id returns a full page of posts we already show: no gap, and a
    // later single new post must not wipe the list.
    [Fact]
    public void AddNewer_FullPageOfKnownPosts_DoesNotFlagAGap()
    {
        var buffer = new TimelineBuffer();
        buffer.Reset(FullPage(newest: 40));

        buffer.AddNewer(FullPage(newest: 40), requestedCount: PageRequest.DefaultCount);
        Assert.False(buffer.PendingHasGap);

        buffer.AddNewer(Page(41), requestedCount: PageRequest.DefaultCount);
        var result = buffer.RevealPending();

        Assert.False(result.ReplacedAll);
        Assert.Equal(PageRequest.DefaultCount + 1, buffer.Items.Count);
        Assert.Equal("41", buffer.Items[0].Id);
    }

    [Fact]
    public void AddNewer_GapStaysSet_AcrossALaterShortPage_AndAppendsContiguously()
    {
        var buffer = new TimelineBuffer();
        buffer.Reset(Page(3, 2, 1));
        buffer.AddNewer(FullPage(newest: 100), requestedCount: PageRequest.DefaultCount);

        var added = buffer.AddNewer(Page(102, 101), requestedCount: PageRequest.DefaultCount);

        Assert.Equal(2, added);
        Assert.True(buffer.PendingHasGap);
        Assert.Equal(PageRequest.DefaultCount + 2, buffer.Pending.Count);
        Assert.Equal(new[] { "102", "101", "100" }, Ids(buffer.Pending.Take(3)));
    }

    [Fact]
    public void AddNewer_SecondFullPageWhileGapped_ReplacesPending()
    {
        var buffer = new TimelineBuffer();
        buffer.Reset(Page(3, 2, 1));
        buffer.AddNewer(FullPage(newest: 100), requestedCount: PageRequest.DefaultCount);

        // Overlaps the old pending head (61) by one post.
        var added = buffer.AddNewer(FullPage(newest: 200), requestedCount: PageRequest.DefaultCount);

        Assert.Equal(PageRequest.DefaultCount, added);
        Assert.Equal(PageRequest.DefaultCount, buffer.Pending.Count);
        Assert.Equal("200", buffer.Pending[0].Id);
        Assert.Equal("161", buffer.Pending[^1].Id);
        Assert.Equal(PageRequest.DefaultCount, buffer.Pending.Select(i => i.Id).Distinct().Count());
        Assert.Equal("200", buffer.NewestId);
        Assert.True(buffer.PendingHasGap);

        var result = buffer.RevealPending();

        Assert.True(result.ReplacedAll);
        Assert.Equal("200", buffer.Items[0].Id);
        Assert.Equal("161", buffer.OldestId);
        Assert.Equal(PageRequest.DefaultCount, buffer.Items.Count);

        // The dropped pending posts are forgotten, so they de-dup correctly if they come back.
        var older = buffer.AppendOlder(Page(100, 160));
        Assert.Equal(new[] { "100", "160" }, Ids(older));
    }

    [Fact]
    public void RevealPending_InsertsAboveItems_InOrder_AndEmptiesPending()
    {
        var buffer = new TimelineBuffer();
        buffer.Reset(Page(3, 2, 1));
        buffer.AddNewer(Page(5, 4), requestedCount: 40);
        var generation = buffer.Generation;

        var result = buffer.RevealPending();

        Assert.False(result.ReplacedAll);
        Assert.Equal(new[] { "5", "4" }, Ids(result.Revealed));
        Assert.Equal(new[] { "5", "4", "3", "2", "1" }, Ids(buffer.Items));
        Assert.Empty(buffer.Pending);
        Assert.Equal(generation, buffer.Generation);
    }

    // Review Focus #3: with a possible gap, revealing replaces the list, and paging older continues
    // from the fresh page instead of leaving a silent hole.
    [Fact]
    public void RevealPending_WithGap_ReplacesItems_AndPagingContinuesFromTheNewOldest()
    {
        var buffer = new TimelineBuffer();
        buffer.Reset(Page(3, 2, 1));
        buffer.AppendOlder(Page());
        Assert.True(buffer.ReachedEnd);
        buffer.AddNewer(FullPage(newest: 100), requestedCount: PageRequest.DefaultCount);
        var generation = buffer.Generation;

        var result = buffer.RevealPending();

        Assert.True(result.ReplacedAll);
        Assert.Equal(PageRequest.DefaultCount, buffer.Items.Count);
        Assert.Equal("100", buffer.Items[0].Id);
        Assert.Equal("61", buffer.OldestId);
        Assert.False(buffer.ReachedEnd);
        Assert.False(buffer.PendingHasGap);
        Assert.NotEqual(generation, buffer.Generation);

        // The replaced posts are forgotten, so paging back down to them shows them again.
        var added = buffer.AppendOlder(Page(60, 3, 2, 1));
        Assert.Equal(new[] { "60", "3", "2", "1" }, Ids(added));
    }

    [Fact]
    public void RevealPending_NothingPending_IsANoOp()
    {
        var buffer = new TimelineBuffer();
        buffer.Reset(Page(2, 1));

        var result = buffer.RevealPending();

        Assert.Empty(result.Revealed);
        Assert.False(result.ReplacedAll);
        Assert.Equal(new[] { "2", "1" }, Ids(buffer.Items));
    }

    [Fact]
    public void Generation_ChangesOnResetAndClear_NotOnAppendOrPlainReveal()
    {
        var buffer = new TimelineBuffer();
        var beforeReset = buffer.Generation;
        buffer.Reset(Page(3));
        var afterReset = buffer.Generation;
        Assert.NotEqual(beforeReset, afterReset);

        buffer.AppendOlder(Page(2));
        buffer.AddNewer(Page(4), requestedCount: 40);
        buffer.RevealPending();
        Assert.Equal(afterReset, buffer.Generation);

        buffer.Clear();
        Assert.NotEqual(afterReset, buffer.Generation);
    }

    [Fact]
    public void Clear_ForgetsEverything()
    {
        var buffer = new TimelineBuffer();
        buffer.Reset(Page(3, 2));
        buffer.AddNewer(Page(4), requestedCount: 40);

        buffer.Clear();

        Assert.False(buffer.HasLoaded);
        Assert.Empty(buffer.Items);
        Assert.Empty(buffer.Pending);
        Assert.Null(buffer.NewestId);
        buffer.Reset(Page(3));
        Assert.Equal(new[] { "3" }, Ids(buffer.Items));
    }
}