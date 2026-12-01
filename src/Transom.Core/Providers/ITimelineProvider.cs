using Transom.Core.Models;

namespace Transom.Core.Providers;

/// <summary>
/// Reads feeds from a platform (SPEC.md §5.2). M3 needs only <see cref="GetFeedAsync"/>; M4 adds
/// <c>GetConversationAsync</c>, <c>ReplyAsync</c> and <c>SetBookmarkAsync</c> and updates every
/// implementation and test double in the same commit (CLAUDE.md Rule 10). Implementations read the
/// token themselves; nothing here takes one (Rule 3).
/// </summary>
public interface ITimelineProvider
{
    /// <summary>Fetches one page of <paramref name="kind"/>, newest first.</summary>
    Task<TimelinePage> GetFeedAsync(FeedKind kind, PageRequest page, CancellationToken cancellationToken);
}