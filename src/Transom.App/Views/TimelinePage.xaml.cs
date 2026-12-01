using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

using Transom.App.Services;
using Transom.App.ViewModels;

namespace Transom.App.Views;

public sealed partial class TimelinePage : Page
{
    private readonly ILogger<TimelinePage> _logger = App.Host.Services.GetRequiredService<ILogger<TimelinePage>>();
    private readonly CancellationTokenSource _polling = new();
    private ScrollViewer? _scrollViewer;
    private bool _pollingStarted;

    public TimelineViewModel ViewModel { get; }

    public TimelinePage()
    {
        ViewModel = App.Host.Services.GetRequiredService<TimelineViewModel>();
        InitializeComponent();
        ViewModel.ScrollToTopRequested += (_, _) => _scrollViewer?.ChangeView(null, 0, null, disableAnimation: true);
        // A first page shorter than the viewport never scrolls, so ViewChanged never fires; check
        // again whenever the list changes (M-2's tall-window case).
        ViewModel.Items.CollectionChanged += (_, _) => DispatcherQueue.TryEnqueue(LoadOlderIfNearBottom);
        Loaded += Page_Loaded;
#if DEBUG
        // Debug builds only: Ctrl+Shift+P polls now, so the pill can be checked without waiting 2 minutes.
        var pollNow = new KeyboardAccelerator { Key = Windows.System.VirtualKey.P, Modifiers = Windows.System.VirtualKeyModifiers.Control | Windows.System.VirtualKeyModifiers.Shift };
        pollNow.Invoked += PollNowAccelerator_Invoked;
        KeyboardAccelerators.Add(pollNow);
#endif
    }

    // NavigationCacheMode="Required" keeps this instance, so Loaded fires on every return to the
    // page: re-check sign-in (Settings may have changed it) and start polling once.
    private async void Page_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            await ViewModel.ActivateAsync(CancellationToken.None);
            if (!_pollingStarted)
            {
                _pollingStarted = true;
                _ = RunPollingAsync();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Activating the timeline failed");
            ViewModel.RefreshErrorMessage = ComposerErrorMessages.Describe(ex);
        }
    }

    // RunPollingAsync only ends by cancellation; anything else is a bug that would silently stop
    // new posts arriving (Rule 11), so say so.
    private async Task RunPollingAsync()
    {
        try
        {
            await ViewModel.RunPollingAsync(_polling.Token);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "The timeline poll loop stopped");
            ViewModel.RefreshErrorMessage = "Stopped checking for new posts. Use Refresh (F5) to check manually.";
        }
    }

#if DEBUG
    private async void PollNowAccelerator_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        try
        {
            args.Handled = true;
            await ViewModel.PollOnceAsync(_polling.Token);
        }
        catch (OperationCanceledException) when (_polling.IsCancellationRequested)
        {
            // The page is going away; nothing to report.
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "The debug poll failed");
            ViewModel.RefreshErrorMessage = ComposerErrorMessages.Describe(ex);
        }
    }
#endif

    private void RefreshAccelerator_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        if (ViewModel.RefreshCommand.CanExecute(null))
        {
            ViewModel.RefreshCommand.Execute(null);
        }
    }

    private void TimelineList_Loaded(object sender, RoutedEventArgs e)
    {
        if (_scrollViewer is not null)
        {
            return;
        }

        _scrollViewer = FindDescendant<ScrollViewer>(TimelineList);
        if (_scrollViewer is null)
        {
            // Rule 11: without this, infinite scroll would silently never trigger.
            _logger.LogError("TimelineList has no ScrollViewer; older posts can't load on scroll");
            ViewModel.LoadOlderErrorMessage = "Couldn't set up scrolling for older posts.";
            return;
        }

        _scrollViewer.ViewChanged += (_, _) => LoadOlderIfNearBottom();
    }

    // Starts loading within two screens of the bottom. LoadOlderCommand.CanExecute is the guard:
    // false while loading, at the end, or after a failure until Retry (Review Focus #1 and #5).
    private void LoadOlderIfNearBottom()
    {
        if (_scrollViewer is not { } sv || !ViewModel.LoadOlderCommand.CanExecute(null))
        {
            return;
        }

        if (sv.ScrollableHeight - sv.VerticalOffset <= sv.ViewportHeight * 2)
        {
            ViewModel.LoadOlderCommand.Execute(null);
        }
    }

    // ListViewItem's accessible name comes from here: x:Bind can't reach the container.
    // It's set on every (re)use, so recycled containers never keep another post's name.
    private void TimelineList_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.Item is TimelineItemViewModel item)
        {
            AutomationProperties.SetName(args.ItemContainer, item.AutomationName);
        }
    }

    // Tag, not DataContext: x:Bind never sets DataContext (CLAUDE.md Style).
    private async void ImageThumbnail_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (((FrameworkElement)sender).Tag is not TimelineImageViewModel image)
            {
                ViewModel.ActionErrorMessage = "Couldn't open that image. Please try again.";
                return;
            }

            await ShowImageViewerAsync(image);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Opening the image viewer failed");
            ViewModel.ActionErrorMessage = ComposerErrorMessages.Describe(ex);
        }
    }

    // Task 11 replaces this with the viewer dialog.
    private Task ShowImageViewerAsync(TimelineImageViewModel image)
        => ViewModel.Items.FirstOrDefault(i => i.Images.Contains(image))?.OpenInBrowserCommand.ExecuteAsync(null) ?? Task.CompletedTask;

    private static T? FindDescendant<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
            {
                return match;
            }

            if (FindDescendant<T>(child) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }
}