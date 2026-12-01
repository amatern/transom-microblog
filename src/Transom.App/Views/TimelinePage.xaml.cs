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

    // A ContentDialog sized to the window (WinUI caps dialogs at 548 px unless the dialog's own
    // resources say otherwise): full-size image, alt text, Previous/Next (and Left/Right) for
    // multi-photo posts, "Open original" and "Close" (Esc). Modal, so no second dialog can start.
    private async Task ShowImageViewerAsync(TimelineImageViewModel start)
    {
        var current = start;
        var image = new Image { Stretch = Stretch.Uniform, MaxHeight = XamlRoot.Size.Height * 0.5 };
        // Cap the decode so a huge original can't cost hundreds of MB; it's still sharper than the window.
        Rendering.CachedImage.SetDecodePixelWidth(image, 2400);
        var alt = new TextBlock { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true, MaxWidth = XamlRoot.Size.Width * 0.8 };
        var position = new TextBlock { Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center };
        var multiple = start.Total > 1 ? Visibility.Visible : Visibility.Collapsed;
        var previous = new Button { Content = "Previous", Visibility = multiple };
        var next = new Button { Content = "Next", Visibility = multiple };
        AutomationProperties.SetName(previous, "Previous image");
        AutomationProperties.SetName(next, "Next image");

        void Show(TimelineImageViewModel shown)
        {
            current = shown;
            Rendering.CachedImage.SetUrl(image, shown.Url);
            AutomationProperties.SetName(image, shown.AltTextOrPlaceholder);
            alt.Text = shown.AltTextOrPlaceholder;
            position.Text = shown.Total > 1 ? $"{shown.Position} of {shown.Total}" : string.Empty;
            previous.IsEnabled = shown.Position > 1;
            next.IsEnabled = shown.Position < shown.Total;
        }

        previous.Click += (_, _) => Show(current.Siblings[current.Position - 2]);
        next.Click += (_, _) => Show(current.Siblings[current.Position]);

        var content = new StackPanel { Spacing = 12 };
        content.Children.Add(image);
        content.Children.Add(alt);
        var navigation = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Visibility = multiple };
        navigation.Children.Add(previous);
        navigation.Children.Add(position);
        navigation.Children.Add(next);
        content.Children.Add(navigation);

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Image",
            Content = new ScrollViewer { Content = content },
            PrimaryButtonText = "Open original",
            CloseButtonText = "Close",
            DefaultButton = ContentDialogButton.Close,
        };
        dialog.Resources["ContentDialogMaxWidth"] = XamlRoot.Size.Width * 0.9;
        dialog.Resources["ContentDialogMaxHeight"] = XamlRoot.Size.Height * 0.95;
        dialog.KeyDown += (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Left && previous.IsEnabled)
            {
                Show(current.Siblings[current.Position - 2]);
                e.Handled = true;
            }
            else if (e.Key == Windows.System.VirtualKey.Right && next.IsEnabled)
            {
                Show(current.Siblings[current.Position]);
                e.Handled = true;
            }
        };

        Show(start);
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            // The parser only emits absolute http(s) image URLs; the check keeps that true here too.
            var opened = ImageUrlPolicy.IsHttpUrl(current.Url)
                && await App.Host.Services.GetRequiredService<ILinkOpener>().OpenAsync(new Uri(current.Url), CancellationToken.None);
            if (!opened)
            {
                ViewModel.ActionErrorMessage = "Couldn't open the image in your browser.";
            }
        }
    }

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