using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Microsoft.Extensions.Logging;

using Transom.App.Services;
using Transom.Core.Credentials;
using Transom.Core.MicroBlog;
using Transom.Core.Models;
using Transom.Core.Providers;
using Transom.Core.Timeline;

namespace Transom.App.ViewModels;

/// <summary>
/// The timeline (SPEC.md §4.1, story U4). Paging and new-post state live in
/// <see cref="TimelineBuffer"/>; this class mirrors it into <see cref="Items"/> and owns the error
/// surfaces. New posts never enter <see cref="Items"/> without a user action (Refresh, or the pill
/// in Task 9), so the reading position can't move on its own. No WinUI types (CLAUDE.md Rule 5).
/// </summary>
public sealed partial class TimelineViewModel : ObservableObject
{
    private readonly ITimelineProvider _provider;
    private readonly ICredentialStore _credentials;
    private readonly ILinkOpener _links;
    private readonly IClipboardService _clipboard;
    private readonly TimeProvider _time;
    private readonly ILogger<TimelineViewModel> _logger;
    private readonly TimelineBuffer _buffer = new();
    private readonly PollSchedule _schedule = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSignInHint), nameof(ShowEmptyState))]
    private bool _isSignedIn;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmptyState))]
    [NotifyCanExecuteChangedFor(nameof(LoadOlderCommand))]
    private bool _isLoading;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LoadOlderCommand))]
    private bool _isLoadingOlder;

    [ObservableProperty]
    private bool _isRefreshing;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmptyState))]
    private string? _loadErrorMessage;

    [ObservableProperty]
    private string? _refreshErrorMessage;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LoadOlderCommand))]
    private string? _loadOlderErrorMessage;

    [ObservableProperty]
    private string? _actionErrorMessage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEndOfFeed))]
    [NotifyCanExecuteChangedFor(nameof(LoadOlderCommand))]
    private bool _reachedEnd;

    public TimelineViewModel(ITimelineProvider provider, ICredentialStore credentials, ILinkOpener links, IClipboardService clipboard, TimeProvider time, ILogger<TimelineViewModel> logger)
    {
        _provider = provider;
        _credentials = credentials;
        _links = links;
        _clipboard = clipboard;
        _time = time;
        _logger = logger;
    }

    /// <summary>Raised when revealed posts should be brought into view.</summary>
    public event EventHandler? ScrollToTopRequested;

    public ObservableCollection<TimelineItemViewModel> Items { get; } = [];

    public bool ShowSignInHint => !IsSignedIn;

    public bool ShowEmptyState => IsSignedIn && _buffer.HasLoaded && !IsLoading && LoadErrorMessage is null && Items.Count == 0;

    public bool ShowEndOfFeed => ReachedEnd && Items.Count > 0;

    /// <summary>Called whenever the page is shown: re-checks sign-in, clears a signed-out
    /// timeline, and loads if nothing has loaded yet.</summary>
    public async Task ActivateAsync(CancellationToken cancellationToken)
    {
        IsSignedIn = _credentials.TryGet(CredentialAccounts.Default) is not null;
        if (!IsSignedIn)
        {
            if (_buffer.HasLoaded || Items.Count > 0)
            {
                _buffer.Clear();
                Items.Clear();
                SyncFromBuffer();
            }

            return;
        }

        if (!_buffer.HasLoaded && !IsLoading)
        {
            await LoadAsync(cancellationToken).ConfigureAwait(true);
        }
    }

    /// <summary>Re-computes every item's relative time; called on each poll tick.</summary>
    public void UpdateRelativeTimes()
    {
        var now = _time.GetLocalNow();
        foreach (var item in Items)
        {
            item.UpdateTime(now);
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPendingPill), nameof(PendingPillText), nameof(PendingPillAutomationName))]
    private int _pendingCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PendingPillText), nameof(PendingPillAutomationName))]
    private bool _pendingHasGap;

    public bool ShowPendingPill => PendingCount > 0;

    public string PendingPillText => PendingHasGap
        ? $"{PendingCount}+ new posts"
        : PendingCount == 1 ? "1 new post" : $"{PendingCount} new posts";

    public string PendingPillAutomationName => $"{PendingPillText}. Show them";

    /// <summary>How long the poll loop waits next (SPEC.md §6.4 back-off included).</summary>
    public TimeSpan NextPollDelay => _schedule.NextDelay;

    [RelayCommand]
    private void ShowPending()
    {
        if (RevealPending())
        {
            ScrollToTopRequested?.Invoke(this, EventArgs.Empty);
        }

        SyncFromBuffer();
    }

    /// <summary>One poll: fetches newer posts into the pending set. Never touches
    /// <see cref="Items"/>, except on an empty list, where there's nothing to disturb. Before a
    /// first successful load it performs the load instead, so launching offline recovers by itself.
    /// Failures show <see cref="RefreshErrorMessage"/> and back off; only the caller's own
    /// cancellation escapes.</summary>
    public async Task PollOnceAsync(CancellationToken cancellationToken)
    {
        if (_credentials.TryGet(CredentialAccounts.Default) is null || IsLoading || IsRefreshing)
        {
            return;
        }

        if (!_buffer.HasLoaded)
        {
            await LoadAsync(cancellationToken).ConfigureAwait(true);
            return;
        }

        try
        {
            await FetchNewerAsync(cancellationToken).ConfigureAwait(true);
            if (Items.Count == 0)
            {
                RevealPending();
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            RecordRefreshFailure(ex);
        }
        finally
        {
            SyncFromBuffer();
            UpdateRelativeTimes();
        }
    }

    /// <summary>Polls on <see cref="NextPollDelay"/> until <paramref name="cancellationToken"/>
    /// is cancelled, then completes normally. <see cref="PollOnceAsync"/> handles every other
    /// failure itself.</summary>
    public async Task RunPollingAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (true)
            {
                await Task.Delay(_schedule.NextDelay, _time, cancellationToken).ConfigureAwait(true);
                await PollOnceAsync(cancellationToken).ConfigureAwait(true);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    [RelayCommand]
    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        IsLoading = true;
        LoadErrorMessage = null;
        try
        {
            var page = await _provider.GetFeedAsync(FeedKind.Timeline, PageRequest.Newest(), cancellationToken).ConfigureAwait(true);
            _buffer.Reset(page);
            ReplaceItems();
            _schedule.RecordSuccess();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _schedule.RecordFailure(ClampedRetryAfter(ex));
            LoadErrorMessage = ComposerErrorMessages.Describe(ex);
            _logger.LogWarning(ex, "Loading the timeline failed");
        }
        finally
        {
            IsLoading = false;
            SyncFromBuffer();
        }
    }

    private bool CanLoadOlder() => !IsLoading && !IsLoadingOlder && !ReachedEnd && LoadOlderErrorMessage is null && _buffer.OldestId is not null;

    [RelayCommand(CanExecute = nameof(CanLoadOlder))]
    private async Task LoadOlderAsync(CancellationToken cancellationToken)
    {
        var oldestId = _buffer.OldestId!;
        var generation = _buffer.Generation;
        IsLoadingOlder = true;
        try
        {
            var page = await _provider.GetFeedAsync(FeedKind.Timeline, PageRequest.OlderThan(oldestId), cancellationToken).ConfigureAwait(true);
            if (generation != _buffer.Generation)
            {
                return; // The list was replaced while this was in flight; the page belongs to the old one.
            }

            var now = _time.GetLocalNow();
            foreach (var item in _buffer.AppendOlder(page))
            {
                Items.Add(CreateItem(item, now));
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            LoadOlderErrorMessage = ComposerErrorMessages.Describe(ex);
            _logger.LogWarning(ex, "Loading older posts failed");
        }
        finally
        {
            IsLoadingOlder = false;
            SyncFromBuffer();
        }
    }

    [RelayCommand]
    private async Task RetryLoadOlderAsync()
    {
        LoadOlderErrorMessage = null;
        if (LoadOlderCommand.CanExecute(null))
        {
            await LoadOlderCommand.ExecuteAsync(null).ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private async Task RefreshAsync(CancellationToken cancellationToken)
    {
        if (!_buffer.HasLoaded)
        {
            await LoadAsync(cancellationToken).ConfigureAwait(true);
            return;
        }

        IsRefreshing = true;
        try
        {
            await FetchNewerAsync(cancellationToken).ConfigureAwait(true);
            if (RevealPending())
            {
                ScrollToTopRequested?.Invoke(this, EventArgs.Empty);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            RecordRefreshFailure(ex);
        }
        finally
        {
            IsRefreshing = false;
            SyncFromBuffer();
        }
    }

    // Fetches posts newer than everything seen into the buffer's Pending; never touches Items.
    private async Task FetchNewerAsync(CancellationToken cancellationToken)
    {
        var generation = _buffer.Generation;
        var request = _buffer.NewestId is { } newest ? PageRequest.NewerThan(newest) : PageRequest.Newest();
        var page = await _provider.GetFeedAsync(FeedKind.Timeline, request, cancellationToken).ConfigureAwait(true);
        if (generation != _buffer.Generation)
        {
            return;
        }

        _buffer.AddNewer(page, request.Count);
        _schedule.RecordSuccess();
        RefreshErrorMessage = null;
    }

    // A bogus Retry-After must not park polling for days (Task 5 review).
    private static TimeSpan? ClampedRetryAfter(Exception ex)
        => (ex as MicropubException)?.RetryAfter is { } wait ? TimeSpan.FromTicks(Math.Min(wait.Ticks, TimeSpan.FromHours(24).Ticks)) : null;

    private void RecordRefreshFailure(Exception ex)
    {
        _schedule.RecordFailure(ClampedRetryAfter(ex));
        RefreshErrorMessage = ComposerErrorMessages.Describe(ex);
        _logger.LogWarning(ex, "Checking for new posts failed");
    }

    // Returns true when anything was revealed.
    private bool RevealPending()
    {
        var result = _buffer.RevealPending();
        if (result.Revealed.Count == 0)
        {
            return false;
        }

        if (result.ReplacedAll)
        {
            ReplaceItems();
        }
        else
        {
            var now = _time.GetLocalNow();
            for (var i = result.Revealed.Count - 1; i >= 0; i--)
            {
                Items.Insert(0, CreateItem(result.Revealed[i], now));
            }
        }

        return true;
    }

    private void ReplaceItems()
    {
        var now = _time.GetLocalNow();
        Items.Clear();
        foreach (var item in _buffer.Items)
        {
            Items.Add(CreateItem(item, now));
        }
    }

    private void SyncFromBuffer()
    {
        ReachedEnd = _buffer.ReachedEnd;
        PendingCount = _buffer.Pending.Count;
        PendingHasGap = _buffer.PendingHasGap;
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(ShowEndOfFeed));
        LoadOlderCommand.NotifyCanExecuteChanged();
    }

    private TimelineItemViewModel CreateItem(TimelineItem item, DateTimeOffset now)
        => new(item, now, _links, _clipboard, message => ActionErrorMessage = message);
}