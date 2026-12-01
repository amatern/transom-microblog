using Transom.Core.Models;
using Transom.Core.Providers;

namespace Transom.App.Tests.TestDoubles;

internal sealed class FakeTimelineProvider : ITimelineProvider
{
    public List<PageRequest> Requests { get; } = [];

    public Func<PageRequest, CancellationToken, Task<TimelinePage>> OnGetFeed { get; set; }
        = (_, _) => Task.FromResult(new TimelinePage([]));

    public Task<TimelinePage> GetFeedAsync(FeedKind kind, PageRequest page, CancellationToken cancellationToken)
    {
        lock (Requests)
        {
            Requests.Add(page);
        }

        return OnGetFeed(page, cancellationToken);
    }

    public static TimelineItem Item(int id) => new(
        id.ToString(),
        $"https://example.blog/{id}",
        $"<p>Post {id}</p>",
        new DateTimeOffset(2026, 9, 27, 12, 0, 0, TimeSpan.Zero),
        new TimelineAuthor("Alice Example", "alice", null, null));

    public static TimelinePage Page(params int[] ids) => new(ids.Select(Item).ToList());

    public static TimelinePage FullPage(int newest) => Page(Enumerable.Range(0, PageRequest.DefaultCount).Select(i => newest - i).ToArray());
}