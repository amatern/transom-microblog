using System.Net;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

using Transom.App.Tests.TestDoubles;
using Transom.App.ViewModels;
using Transom.Core.Credentials;
using Transom.Core.MicroBlog;
using Transom.Core.Models;

using static Transom.App.Tests.TestDoubles.FakeTimelineProvider;

namespace Transom.App.Tests.ViewModels;

public class TimelineViewModelTests
{
    private static InMemoryCredentialStore SignedIn()
    {
        var store = new InMemoryCredentialStore();
        store.Save(CredentialAccounts.Default, "test-token");
        return store;
    }

    internal static TimelineViewModel Build(FakeTimelineProvider provider, ICredentialStore? credentials = null, TimeProvider? time = null)
        => new(provider, credentials ?? SignedIn(), new FakeLinkOpener(), new FakeClipboardService(),
            time ?? new FakeTimeProvider(new DateTimeOffset(2026, 9, 27, 13, 0, 0, TimeSpan.Zero)),
            NullLogger<TimelineViewModel>.Instance);

    private static string[] Ids(TimelineViewModel vm) => vm.Items.Select(i => i.Id).ToArray();

    [Fact]
    public async Task Activate_SignedOut_ShowsTheHint_AndRequestsNothing()
    {
        var provider = new FakeTimelineProvider();
        var vm = Build(provider, new InMemoryCredentialStore());

        await vm.ActivateAsync(CancellationToken.None);

        Assert.True(vm.ShowSignInHint);
        Assert.False(vm.ShowEmptyState);
        Assert.Empty(provider.Requests);
    }

    [Fact]
    public async Task Activate_SignedIn_LoadsTheNewestPage_Once()
    {
        var provider = new FakeTimelineProvider { OnGetFeed = (_, _) => Task.FromResult(Page(3, 2, 1)) };
        var vm = Build(provider);

        await vm.ActivateAsync(CancellationToken.None);
        await vm.ActivateAsync(CancellationToken.None);

        Assert.Equal(new[] { "3", "2", "1" }, Ids(vm));
        Assert.Single(provider.Requests);
        Assert.False(vm.IsLoading);
    }

    [Fact]
    public async Task Activate_AfterSignOut_ClearsTheTimeline()
    {
        var credentials = SignedIn();
        var provider = new FakeTimelineProvider { OnGetFeed = (_, _) => Task.FromResult(Page(3, 2, 1)) };
        var vm = Build(provider, credentials);
        await vm.ActivateAsync(CancellationToken.None);

        credentials.Remove(CredentialAccounts.Default);
        await vm.ActivateAsync(CancellationToken.None);

        Assert.Empty(vm.Items);
        Assert.True(vm.ShowSignInHint);
    }

    [Fact]
    public async Task Load_Offline_ShowsTheOfflineMessage_AndNoEmptyState()
    {
        var provider = new FakeTimelineProvider { OnGetFeed = (_, _) => throw new MicropubException(null, "No such host is known.") };
        var vm = Build(provider);

        await vm.ActivateAsync(CancellationToken.None);

        Assert.Equal("You appear to be offline. Check your connection and try again.", vm.LoadErrorMessage);
        Assert.False(vm.ShowEmptyState);
        Assert.False(vm.IsLoading);
    }

    [Fact]
    public async Task Load_TokenRejected_SaysSo()
    {
        var provider = new FakeTimelineProvider { OnGetFeed = (_, _) => throw new MicropubException(HttpStatusCode.Unauthorized, "App token was not valid.") };
        var vm = Build(provider);

        await vm.ActivateAsync(CancellationToken.None);

        Assert.Equal("Your app token was rejected. Paste a new one in Settings.", vm.LoadErrorMessage);
    }

    [Fact]
    public async Task Load_EmptyTimeline_ShowsTheEmptyState()
    {
        var vm = Build(new FakeTimelineProvider());

        await vm.ActivateAsync(CancellationToken.None);

        Assert.True(vm.ShowEmptyState);
        Assert.False(vm.LoadOlderCommand.CanExecute(null));
    }

    [Fact]
    public async Task LoadOlder_UsesTheOldestShownId_AndAppendsBelow()
    {
        var provider = new FakeTimelineProvider
        {
            OnGetFeed = (request, _) => Task.FromResult(request.BeforeId == "1" ? Page(1, 0) : Page(3, 2, 1)),
        };
        var vm = Build(provider);
        await vm.ActivateAsync(CancellationToken.None);

        await vm.LoadOlderCommand.ExecuteAsync(null);

        Assert.Equal("1", provider.Requests[1].BeforeId);
        Assert.Equal(new[] { "3", "2", "1", "0" }, Ids(vm));
    }

    // Review Focus #1: the end of the feed stops requests for good.
    [Fact]
    public async Task LoadOlder_AtEnd_CommandDisabled_NoFurtherRequests()
    {
        var provider = new FakeTimelineProvider
        {
            OnGetFeed = (request, _) => Task.FromResult(request.BeforeId is null ? Page(2, 1) : Page()),
        };
        var vm = Build(provider);
        await vm.ActivateAsync(CancellationToken.None);

        await vm.LoadOlderCommand.ExecuteAsync(null);

        Assert.True(vm.ReachedEnd);
        Assert.True(vm.ShowEndOfFeed);
        Assert.False(vm.LoadOlderCommand.CanExecute(null));
        Assert.Equal(2, provider.Requests.Count);
    }

    [Fact]
    public async Task LoadOlder_WhileOneIsInFlight_CannotStartAnother()
    {
        var gate = new TaskCompletionSource<TimelinePage>();
        var provider = new FakeTimelineProvider
        {
            OnGetFeed = (request, _) => request.BeforeId is null ? Task.FromResult(Page(2, 1)) : gate.Task,
        };
        var vm = Build(provider);
        await vm.ActivateAsync(CancellationToken.None);

        var first = vm.LoadOlderCommand.ExecuteAsync(null);

        Assert.True(vm.IsLoadingOlder);
        Assert.False(vm.LoadOlderCommand.CanExecute(null));
        gate.SetResult(Page(0));
        await first;
        Assert.Equal(2, provider.Requests.Count);
    }

    // Review Focus #5: no request storm from the near-bottom trigger after a failure.
    [Fact]
    public async Task LoadOlder_Failure_KeepsItems_ShowsFooterError_AndDisablesAutoTriggerUntilRetry()
    {
        var fail = true;
        var provider = new FakeTimelineProvider
        {
            OnGetFeed = (request, _) => request.BeforeId is null
                ? Task.FromResult(Page(2, 1))
                : fail ? throw new MicropubException(null, "offline") : Task.FromResult(Page(0)),
        };
        var vm = Build(provider);
        await vm.ActivateAsync(CancellationToken.None);

        await vm.LoadOlderCommand.ExecuteAsync(null);

        Assert.Equal(new[] { "2", "1" }, Ids(vm));
        Assert.NotNull(vm.LoadOlderErrorMessage);
        Assert.False(vm.LoadOlderCommand.CanExecute(null));

        fail = false;
        await vm.RetryLoadOlderCommand.ExecuteAsync(null);

        Assert.Null(vm.LoadOlderErrorMessage);
        Assert.Equal(new[] { "2", "1", "0" }, Ids(vm));
    }

    [Fact]
    public async Task Refresh_RevealsNewPostsAtTheTop_AndAsksToScrollThere()
    {
        var provider = new FakeTimelineProvider
        {
            OnGetFeed = (request, _) => Task.FromResult(request.SinceId == "3" ? Page(5, 4) : Page(3, 2, 1)),
        };
        var vm = Build(provider);
        await vm.ActivateAsync(CancellationToken.None);
        var scrolled = 0;
        vm.ScrollToTopRequested += (_, _) => scrolled++;

        await vm.RefreshCommand.ExecuteAsync(null);

        Assert.Equal(new[] { "5", "4", "3", "2", "1" }, Ids(vm));
        Assert.Equal(1, scrolled);
        Assert.Null(vm.RefreshErrorMessage);
    }

    // Review Focus #5.
    [Fact]
    public async Task Refresh_Failure_KeepsEverything_AndWarns()
    {
        var provider = new FakeTimelineProvider
        {
            OnGetFeed = (request, _) => request.SinceId is null ? Task.FromResult(Page(3, 2, 1)) : throw new MicropubException(null, "offline"),
        };
        var vm = Build(provider);
        await vm.ActivateAsync(CancellationToken.None);

        await vm.RefreshCommand.ExecuteAsync(null);

        Assert.Equal(new[] { "3", "2", "1" }, Ids(vm));
        Assert.Equal("You appear to be offline. Check your connection and try again.", vm.RefreshErrorMessage);
        Assert.False(vm.IsRefreshing);
    }

    // Review Focus #5: an older page that lands after the list was replaced belongs to the old list.
    [Fact]
    public async Task LoadOlder_ResultDiscarded_WhenListReplacedMeanwhile()
    {
        var older = new TaskCompletionSource<TimelinePage>();
        var provider = new FakeTimelineProvider
        {
            OnGetFeed = (request, _) => request switch
            {
                { BeforeId: not null } => older.Task,
                { SinceId: not null } => Task.FromResult(FullPage(newest: 100)),
                _ => Task.FromResult(Page(3, 2, 1)),
            },
        };
        var vm = Build(provider);
        await vm.ActivateAsync(CancellationToken.None);

        var loadingOlder = vm.LoadOlderCommand.ExecuteAsync(null);
        await vm.RefreshCommand.ExecuteAsync(null);
        older.SetResult(Page(0));
        await loadingOlder;

        Assert.Equal(PageRequest.DefaultCount, vm.Items.Count);
        Assert.Equal("100", vm.Items[0].Id);
        Assert.DoesNotContain(vm.Items, i => i.Id == "0");
    }

    [Fact]
    public async Task ItemAction_Failure_ShowsTheActionError()
    {
        var provider = new FakeTimelineProvider { OnGetFeed = (_, _) => Task.FromResult(Page(1)) };
        var links = new FakeLinkOpener { Result = false };
        var vm = new TimelineViewModel(provider, SignedIn(), links, new FakeClipboardService(), TimeProvider.System, NullLogger<TimelineViewModel>.Instance);
        await vm.ActivateAsync(CancellationToken.None);

        await vm.Items[0].OpenInBrowserCommand.ExecuteAsync(null);

        Assert.Equal("Couldn't open the post in your browser.", vm.ActionErrorMessage);
    }
}