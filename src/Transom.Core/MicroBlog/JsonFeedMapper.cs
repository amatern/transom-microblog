using System.Globalization;

using Transom.Core.Models;

namespace Transom.Core.MicroBlog;

/// <summary>Maps the JSON Feed wire format to <see cref="TimelinePage"/>, normalizing what the
/// feed doesn't guarantee: an item without an id is skipped (it can't be paged or
/// de-duplicated); blank strings become null; an unparseable date becomes null.</summary>
public static class JsonFeedMapper
{
    /// <summary>Maps <paramref name="feed"/> (null means an empty page).</summary>
    public static TimelinePage ToPage(JsonFeed? feed)
    {
        var items = new List<TimelineItem>();
        foreach (var dto in feed?.Items ?? [])
        {
            if (dto is null || string.IsNullOrWhiteSpace(dto.Id))
            {
                continue;
            }

            items.Add(new TimelineItem(
                dto.Id,
                NullIfBlank(dto.Url),
                dto.ContentHtml ?? string.Empty,
                ParseDate(dto.DatePublished),
                new TimelineAuthor(
                    NullIfBlank(dto.Author?.Name),
                    NullIfBlank(dto.Author?.MicroBlog?.Username),
                    NullIfBlank(dto.Author?.Url),
                    NullIfBlank(dto.Author?.Avatar))));
        }

        return new TimelinePage(items);
    }

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static DateTimeOffset? ParseDate(string? value)
        => DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed) ? parsed : null;
}