namespace Transom.Core.Caching;

/// <summary>Size and last-use bookkeeping for a size-capped cache (SPEC.md §8: 200 MB, LRU). Only
/// the bookkeeping; the caller owns the files and deletes what <see cref="EvictToFit"/> returns.
/// Not thread-safe; callers serialize access.</summary>
public sealed class LruCacheIndex
{
    private readonly Dictionary<string, (long Size, DateTimeOffset LastUsed)> _entries = new(StringComparer.Ordinal);

    /// <summary>Total size of all entries.</summary>
    public long TotalBytes { get; private set; }

    /// <summary>Number of entries.</summary>
    public int Count => _entries.Count;

    /// <summary>Adds or updates an entry and marks it used at <paramref name="accessedAt"/>.</summary>
    public void Touch(string key, long sizeBytes, DateTimeOffset accessedAt)
    {
        if (_entries.TryGetValue(key, out var existing))
        {
            TotalBytes -= existing.Size;
        }

        _entries[key] = (sizeBytes, accessedAt);
        TotalBytes += sizeBytes;
    }

    /// <summary>Removes an entry if present.</summary>
    public void Remove(string key)
    {
        if (_entries.Remove(key, out var existing))
        {
            TotalBytes -= existing.Size;
        }
    }

    /// <summary>Removes least-recently-used entries until <see cref="TotalBytes"/> is at most
    /// <paramref name="capacityBytes"/>.</summary>
    /// <returns>The removed keys, oldest first.</returns>
    public IReadOnlyList<string> EvictToFit(long capacityBytes)
    {
        var evicted = new List<string>();
        foreach (var (key, _) in _entries.OrderBy(e => e.Value.LastUsed).ThenBy(e => e.Key, StringComparer.Ordinal).ToList())
        {
            if (TotalBytes <= capacityBytes)
            {
                break;
            }

            Remove(key);
            evicted.Add(key);
        }

        return evicted;
    }
}