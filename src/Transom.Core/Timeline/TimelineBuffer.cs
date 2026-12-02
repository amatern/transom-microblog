using Transom.Core.Models;

namespace Transom.Core.Timeline;

/// <summary>What <see cref="TimelineBuffer.RevealPending"/> did: the posts it revealed (newest
/// first), and whether they replaced the whole list rather than going on top of it.</summary>
public sealed record RevealResult(IReadOnlyList<TimelineItem> Revealed, bool ReplacedAll);

/// <summary>
/// The timeline's paging state: the posts shown (<see cref="Items"/>) and the new posts that have
/// arrived but aren't shown yet (<see cref="Pending"/>, behind the "N new posts" pill, SPEC.md
/// §4.1). Every post id appears at most once across both. New posts only ever enter
/// <see cref="Pending"/>, so a poll can't move what the user is reading. Not thread-safe:
/// single-threaded (UI) use only.
/// </summary>
public sealed class TimelineBuffer
{
    private readonly List<TimelineItem> _items = [];
    private readonly List<TimelineItem> _pending = [];
    private readonly HashSet<string> _ids = new(StringComparer.Ordinal);

    /// <summary>Posts shown, newest first.</summary>
    public IReadOnlyList<TimelineItem> Items => _items;

    /// <summary>Posts newer than <see cref="Items"/> that haven't been revealed, newest first.</summary>
    public IReadOnlyList<TimelineItem> Pending => _pending;

    /// <summary>True once a first page has loaded (even an empty one).</summary>
    public bool HasLoaded { get; private set; }

    /// <summary>True when there is nothing older to load; stops infinite scroll for good.</summary>
    public bool ReachedEnd { get; private set; }

    /// <summary>True when a poll came back full, so posts between <see cref="Pending"/> and
    /// <see cref="Items"/> may be missing; revealing then replaces the list.</summary>
    public bool PendingHasGap { get; private set; }

    /// <summary>Changes whenever <see cref="Items"/> is replaced wholesale. A caller that awaited
    /// a page compares it before and after, and drops the page if the list changed meanwhile.</summary>
    public int Generation { get; private set; }

    /// <summary>Cursor for <c>before_id</c>: the oldest shown post.</summary>
    public string? OldestId => _items.Count > 0 ? _items[^1].Id : null;

    /// <summary>Cursor for <c>since_id</c>: the newest post seen, pending included.</summary>
    public string? NewestId => _pending.Count > 0 ? _pending[0].Id : _items.Count > 0 ? _items[0].Id : null;

    /// <summary>Replaces everything with a first page.</summary>
    public void Reset(TimelinePage page)
    {
        ClearState();
        foreach (var item in page.Items)
        {
            if (_ids.Add(item.Id))
            {
                _items.Add(item);
            }
        }

        HasLoaded = true;
        ReachedEnd = _items.Count == 0;
    }

    /// <summary>Appends an older page below <see cref="Items"/>, skipping posts already present.
    /// A page that adds nothing (empty, or all duplicates) marks <see cref="ReachedEnd"/>.</summary>
    /// <returns>The posts appended, in order.</returns>
    public IReadOnlyList<TimelineItem> AppendOlder(TimelinePage page)
    {
        var added = new List<TimelineItem>();
        foreach (var item in page.Items)
        {
            if (_ids.Add(item.Id))
            {
                _items.Add(item);
                added.Add(item);
            }
        }

        if (added.Count == 0)
        {
            ReachedEnd = true;
        }

        return added;
    }

    /// <summary>Adds a newer page (from <c>since_id</c>) to <see cref="Pending"/>, skipping posts
    /// already present. A page of <paramref name="requestedCount"/> or more that brings in new posts
    /// may not reach back to what's shown, so it flags <see cref="PendingHasGap"/>. When the flag is
    /// already set and another full page arrives, that page is the newest and replaces
    /// <see cref="Pending"/> (a gap reveal replaces the list anyway), so no unrecorded hole remains.</summary>
    /// <returns>How many posts were new.</returns>
    public int AddNewer(TimelinePage page, int requestedCount)
    {
        var full = page.Items.Count >= requestedCount;

        if (PendingHasGap && full)
        {
            var pendingIds = _pending.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var replacement = new List<TimelineItem>();
            foreach (var item in page.Items)
            {
                var shown = _ids.Contains(item.Id) && !pendingIds.Contains(item.Id);
                if (!shown && seen.Add(item.Id))
                {
                    replacement.Add(item);
                }
            }

            if (replacement.Count > 0)
            {
                foreach (var id in pendingIds)
                {
                    _ids.Remove(id);
                }

                foreach (var item in replacement)
                {
                    _ids.Add(item.Id);
                }

                _pending.Clear();
                _pending.AddRange(replacement);
                return replacement.Count;
            }
        }

        var fresh = new List<TimelineItem>();
        foreach (var item in page.Items)
        {
            if (_ids.Add(item.Id))
            {
                fresh.Add(item);
            }
        }

        _pending.InsertRange(0, fresh);
        if (full && fresh.Count > 0)
        {
            PendingHasGap = true;
        }

        return fresh.Count;
    }

    /// <summary>Moves <see cref="Pending"/> into <see cref="Items"/>: on top, or replacing the
    /// list when <see cref="PendingHasGap"/> is set.</summary>
    public RevealResult RevealPending()
    {
        if (_pending.Count == 0)
        {
            return new RevealResult([], ReplacedAll: false);
        }

        var revealed = _pending.ToList();
        var replaceAll = PendingHasGap;
        if (replaceAll)
        {
            foreach (var old in _items)
            {
                _ids.Remove(old.Id);
            }

            _items.Clear();
            _items.AddRange(revealed);
            ReachedEnd = false;
            Generation++;
        }
        else
        {
            _items.InsertRange(0, revealed);
        }

        _pending.Clear();
        PendingHasGap = false;
        return new RevealResult(revealed, replaceAll);
    }

    /// <summary>Forgets everything, e.g. after sign-out.</summary>
    public void Clear()
    {
        ClearState();
        HasLoaded = false;
        ReachedEnd = false;
    }

    private void ClearState()
    {
        _items.Clear();
        _pending.Clear();
        _ids.Clear();
        PendingHasGap = false;
        Generation++;
    }
}