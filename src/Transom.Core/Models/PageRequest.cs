namespace Transom.Core.Models;

/// <summary>Which page of a feed to fetch (SPEC.md §6.3 pagination: <c>count</c>,
/// <c>before_id</c> for older, <c>since_id</c> for newer). At most one cursor is set, which is
/// why construction goes through the three factory methods.</summary>
public sealed record PageRequest
{
    /// <summary>Posts per page when the caller doesn't say. Also the server's maximum (SPEC.md §6.3).</summary>
    public const int DefaultCount = 40;

    private PageRequest(int count, string? beforeId, string? sinceId)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        Count = count;
        BeforeId = beforeId;
        SinceId = sinceId;
    }

    /// <summary>Maximum number of posts to return.</summary>
    public int Count { get; }

    /// <summary>Return posts older than this id.</summary>
    public string? BeforeId { get; }

    /// <summary>Return posts newer than this id.</summary>
    public string? SinceId { get; }

    /// <summary>The newest page.</summary>
    public static PageRequest Newest(int count = DefaultCount) => new(count, null, null);

    /// <summary>The page just older than <paramref name="beforeId"/>.</summary>
    public static PageRequest OlderThan(string beforeId, int count = DefaultCount) => new(count, beforeId, null);

    /// <summary>Posts newer than <paramref name="sinceId"/>.</summary>
    public static PageRequest NewerThan(string sinceId, int count = DefaultCount) => new(count, null, sinceId);
}