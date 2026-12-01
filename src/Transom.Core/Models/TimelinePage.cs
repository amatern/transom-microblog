namespace Transom.Core.Models;

/// <summary>One page of a feed, newest first, in the server's order.</summary>
public sealed record TimelinePage(IReadOnlyList<TimelineItem> Items);