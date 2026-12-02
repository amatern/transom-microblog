namespace Transom.Core.Models;

/// <summary>Which feed to read. M4 adds Mentions, Discover, Bookmarks and a user's posts.</summary>
public enum FeedKind
{
    /// <summary>The signed-in user's home timeline.</summary>
    Timeline,
}