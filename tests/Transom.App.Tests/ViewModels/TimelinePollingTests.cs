using System.Net;

using Microsoft.Extensions.Time.Testing;

using Transom.App.Tests.TestDoubles;
using Transom.Core.Credentials;
using Transom.Core.MicroBlog;
using Transom.Core.Models;

using static Transom.App.Tests.TestDoubles.FakeTimelineProvider;

namespace Transom.App.Tests.ViewModels;

public class TimelinePollingTests
{
    private static string[] Ids(Transom.App.ViewModels.TimelineViewModel vm) => vm.Items.Select(i => i.Id).ToArray();

    private static FakeTimelineProvider NewerThan3Returns(TimelinePage newer) => new()
    {
        OnGetFeed = (request, _) => Task.FromResult(request.SinceId is null ? Page(3, 2, 1) : newer),
    };

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("Condition not reached within 5 s.");
            }

            await Task.Delay(10);
        }
    }

    // Review Focus #2: the poll never moves what the user is reading.
    [Fact]
    public async Task PollOnce_AddsToPending_NeverTouchesItems()
    {
        var vm = TimelineViewModelTests.Build(NewerThan3Returns(Page(5, 4)));
        await vm.ActivateAsync(CancellationToken.None);
        var before = vm.Items.ToList();

        await vm.PollOnceAsync(CancellationToken.None);

        Assert.Equal(before, vm.Items);
        Assert.Equal(2, vm.PendingCount);
        Assert.True(vm.ShowPendingPill);
        Assert.Equal("2 new posts", vm.PendingPillText);
    }

    // Review Focus #3.
    [Fact]
    public async Task PollOnce_Twice_CountsWithoutDuplicates_AndAsksFromTheNewestPending()
    {
        var provider = new FakeTimelineProvider
        {
            OnGetFeed = (request, _) => Task.FromResult(request.SinceId switch
            {
                null => Page(3, 2, 1),
                "3" => Page(5, 4),
                _ => Page(6, 5),
            }),
        };
        var vm = TimelineViewModelTests.Build(provider);
        await vm.ActivateAsync(CancellationToken.None);

        await vm.PollOnceAsync(CancellationToken.None);
        await vm.PollOnceAsync(CancellationToken.None);

        Assert.Equal("5", provider.Requests[2].SinceId);
        Assert.Equal(3, vm.PendingCount);
    }

    [Fact]
    public async Task PendingPillText_Singular()
    {
        var vm = TimelineViewModelTests.Build(NewerThan3Returns(Page(4)));
        await vm.ActivateAsync(CancellationToken.None);

        await vm.PollOnceAsync(CancellationToken.None);

        Assert.Equal("1 new post", vm.PendingPillText);
    }

    [Fact]
    public async Task PendingPillText_PossibleGap_SaysPlus()
    {
        var vm = TimelineViewModelTests.Build(NewerThan3Returns(FullPage(newest: 100)));
        await vm.ActivateAsync(CancellationToken.None);

        await vm.PollOnceAsync(CancellationToken.None);

        Assert.Equal("40+ new posts", vm.PendingPillText);
    }

    // Review Focus #3: the pill and the list agree.
    [Fact]
    public async Task ShowPending_InsertsExactlyThePendingPostsAtTop()
    {
        var vm = TimelineViewModelTests.Build(NewerThan3Returns(Page(5, 4)));
        await vm.ActivateAsync(CancellationToken.None);
        await vm.PollOnceAsync(CancellationToken.None);
        var scrolled = 0;
        vm.ScrollToTopRequested += (_, _) => scrolled++;

        vm.ShowPendingCommand.Execute(null);

        Assert.Equal(new[] { "5", "4", "3", "2", "1" }, Ids(vm));
        Assert.Equal(0, vm.PendingCount);
        Assert.False(vm.ShowPendingPill);
        Assert.Equal(1, scrolled);
    }

    [Fact]
    public async Task ShowPending_WithGap_ReplacesList_AndPagingContinuesFromTheNewOldest()
    {
        var provider = new FakeTimelineProvider
        {
            OnGetFeed = (request, _) => Task.FromResult(request switch
            {
                { SinceId: not null } => FullPage(newest: 100),
                { BeforeId: not null } => Page(60),
                _ => Page(3, 2, 1),
            }),
        };
        var vm = TimelineViewModelTests.Build(provider);
        await vm.ActivateAsync(CancellationToken.None);
        await vm.PollOnceAsync(CancellationToken.None);

        vm.ShowPendingCommand.Execute(null);
        await vm.LoadOlderCommand.ExecuteAsync(null);

        Assert.Equal("100", vm.Items[0].Id);
        Assert.Equal("61", provider.Requests[^1].BeforeId);
        Assert.Equal("60", vm.Items[^1].Id);
    }

    // Review Focus #5 and #8.
    [Fact]
    public async Task PollOnce_Failure_KeepsEverything_AndBacksOff()
    {
        var provider = new FakeTimelineProvider
        {
            OnGetFeed = (request, _) => request.SinceId is null ? Task.FromResult(Page(3, 2, 1)) : throw new MicropubException(null, "offline"),
        };
        var vm = TimelineViewModelTests.Build(provider);
        await vm.ActivateAsync(CancellationToken.None);

        await vm.PollOnceAsync(CancellationToken.None);

        Assert.Equal(new[] { "3", "2", "1" }, Ids(vm));
        Assert.Equal(0, vm.PendingCount);
        Assert.Equal("You appear to be offline. Check your connection and try again.", vm.RefreshErrorMessage);
        Assert.Equal(TimeSpan.FromMinutes(4), vm.NextPollDelay);
    }

    // Review Focus #8.
    [Fact]
    public async Task PollOnce_TooManyRequests_HonoursRetryAfter()
    {
        var provider = new FakeTimelineProvider
        {
            OnGetFeed = (request, _) => request.SinceId is null
                ? Task.FromResult(Page(3, 2, 1))
                : throw new MicropubException(HttpStatusCode.TooManyRequests, "Request failed.") { RetryAfter = TimeSpan.FromMinutes(45) },
        };
        var vm = TimelineViewModelTests.Build(provider);
        await vm.ActivateAsync(CancellationToken.None);

        await vm.PollOnceAsync(CancellationToken.None);

        Assert.Equal(TimeSpan.FromMinutes(45), vm.NextPollDelay);
    }

    [Fact]
    public async Task PollOnce_AbsurdRetryAfter_IsClampedToADay()
    {
        var provider = new FakeTimelineProvider
        {
            OnGetFeed = (request, _) => request.SinceId is null
                ? Task.FromResult(Page(3, 2, 1))
                : throw new MicropubException(HttpStatusCode.TooManyRequests, "Request failed.") { RetryAfter = TimeSpan.FromDays(400) },
        };
        var vm = TimelineViewModelTests.Build(provider);
        await vm.ActivateAsync(CancellationToken.None);

        await vm.PollOnceAsync(CancellationToken.None);

        Assert.Equal(TimeSpan.FromHours(24), vm.NextPollDelay);
    }

    [Fact]
    public async Task PollOnce_SuccessAfterFailure_ClearsTheWarning_AndTheBackOff()
    {
        var fail = true;
        var provider = new FakeTimelineProvider
        {
            OnGetFeed = (request, _) => request.SinceId is null
                ? Task.FromResult(Page(3, 2, 1))
                : fail ? throw new MicropubException(null, "offline") : Task.FromResult(Page(4)),
        };
        var vm = TimelineViewModelTests.Build(provider);
        await vm.ActivateAsync(CancellationToken.None);
        await vm.PollOnceAsync(CancellationToken.None);

        fail = false;
        await vm.PollOnceAsync(CancellationToken.None);

        Assert.Null(vm.RefreshErrorMessage);
        Assert.Equal(TimeSpan.FromMinutes(2), vm.NextPollDelay);
        Assert.Equal(1, vm.PendingCount);
    }

    // Review Focus #5: offline at launch recovers by itself.
    [Fact]
    public async Task PollOnce_BeforeFirstSuccessfulLoad_LoadsTheTimeline()
    {
        var offline = true;
        var provider = new FakeTimelineProvider
        {
            OnGetFeed = (_, _) => offline ? throw new MicropubException(null, "offline") : Task.FromResult(Page(3, 2, 1)),
        };
        var vm = TimelineViewModelTests.Build(provider);
        await vm.ActivateAsync(CancellationToken.None);
        Assert.NotNull(vm.LoadErrorMessage);

        offline = false;
        await vm.PollOnceAsync(CancellationToken.None);

        Assert.Null(vm.LoadErrorMessage);
        Assert.Equal(new[] { "3", "2", "1" }, Ids(vm));
    }

    [Fact]
    public async Task PollOnce_OnAnEmptyTimeline_ShowsNewPostsDirectly()
    {
        var hasPosts = false;
        var provider = new FakeTimelineProvider
        {
            OnGetFeed = (_, _) => Task.FromResult(hasPosts ? Page(1) : Page()),
        };
        var vm = TimelineViewModelTests.Build(provider);
        await vm.ActivateAsync(CancellationToken.None);
        Assert.True(vm.ShowEmptyState);
        hasPosts = true;

        await vm.PollOnceAsync(CancellationToken.None);

        Assert.Equal(new[] { "1" }, Ids(vm));
        Assert.Equal(0, vm.PendingCount);
    }

    [Fact]
    public async Task PollOnce_SignedOutMeanwhile_RequestsNothing()
    {
        var credentials = new InMemoryCredentialStore();
        credentials.Save(CredentialAccounts.Default, "test-token");
        var provider = NewerThan3Returns(Page(4));
        var vm = TimelineViewModelTests.Build(provider, credentials);
        await vm.ActivateAsync(CancellationToken.None);

        credentials.Remove(CredentialAccounts.Default);
        await vm.PollOnceAsync(CancellationToken.None);

        Assert.Single(provider.Requests);
    }

    [Fact]
    public async Task RunPolling_WaitsTheInterval_ThenPollsFromTheNewestPost_AndStopsQuietly()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 9, 27, 13, 0, 0, TimeSpan.Zero));
        var provider = NewerThan3Returns(Page(4));
        var vm = TimelineViewModelTests.Build(provider, time: time);
        await vm.ActivateAsync(CancellationToken.None);
        using var cts = new CancellationTokenSource();

        var loop = vm.RunPollingAsync(cts.Token);
        time.Advance(TimeSpan.FromSeconds(119));
        Assert.Single(provider.Requests);

        time.Advance(TimeSpan.FromSeconds(1));
        await WaitUntilAsync(() => vm.PendingCount == 1);
        Assert.Equal("3", provider.Requests[1].SinceId);

        cts.Cancel();
        await loop.WaitAsync(TimeSpan.FromSeconds(5));
    }
}