namespace Transom.Core.Models;

/// <summary>Who wrote a timeline post. Every field is optional because the feed doesn't
/// guarantee any of them. <see cref="AvatarUrl"/> is null (never empty or whitespace) when there
/// is no usable avatar; M1's crash came from binding an empty avatar string.</summary>
public sealed record TimelineAuthor(string? Name, string? Username, string? Url, string? AvatarUrl)
{
    /// <summary>The name to show: the display name, else <c>@username</c>, else "Unknown".</summary>
    public string DisplayName => !string.IsNullOrWhiteSpace(Name)
        ? Name
        : !string.IsNullOrWhiteSpace(Username) ? $"@{Username}" : "Unknown";
}

/// <summary>One post in a feed (SPEC.md §6.3). <see cref="Id"/> is the paging cursor and the
/// de-duplication key; <see cref="Url"/> is null when the feed gave none (Open in browser is then
/// unavailable).</summary>
public sealed record TimelineItem(string Id, string? Url, string ContentHtml, DateTimeOffset? Published, TimelineAuthor Author);