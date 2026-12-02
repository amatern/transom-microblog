using System.Globalization;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Transom.App.Services;
using Transom.Core.Models;
using Transom.Core.Rendering;

using TimeText = Transom.Core.Timeline.RelativeTime;

namespace Transom.App.ViewModels;

/// <summary>One post in the timeline list. The HTML is parsed lazily, the first time the list
/// realizes the item, so only visible posts pay for parsing. No WinUI types (CLAUDE.md Rule 5).</summary>
public sealed partial class TimelineItemViewModel : ObservableObject
{
    private readonly TimelineItem _item;
    private readonly ILinkOpener _links;
    private readonly IClipboardService _clipboard;
    private readonly Action<string> _reportError;
    private readonly Lazy<RichContent> _content;
    private readonly Lazy<IReadOnlyList<TimelineImageViewModel>> _images;

    [ObservableProperty]
    private string _relativeTime = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AutomationName))]
    private string _relativeTimeSpoken = string.Empty;

    [ObservableProperty]
    private string _absoluteTime = string.Empty;

    public TimelineItemViewModel(TimelineItem item, DateTimeOffset now, ILinkOpener links, IClipboardService clipboard, Action<string> reportError)
    {
        _item = item;
        _links = links;
        _clipboard = clipboard;
        _reportError = reportError;
        _content = new(() => HtmlContentParser.Parse(item.ContentHtml, Uri.TryCreate(item.Url, UriKind.Absolute, out var postUri) ? postUri : null));
        _images = new(() => TimelineImageViewModel.For(Content.Images));
        UpdateTime(now);
    }

    public string Id => _item.Id;
    public string AuthorDisplayName => _item.Author.DisplayName;
    public string AuthorHandle => _item.Author.Username is { } username ? $"@{username}" : string.Empty;
    public string? AvatarUrl => _item.Author.AvatarUrl;
    public string? Url => _item.Url;
    public RichContent Content => _content.Value;
    public IReadOnlyList<TimelineImageViewModel> Images => _images.Value;
    public bool HasImages => Images.Count > 0;
    public bool ShowUnsupportedContentNotice => Content.HasUnsupportedContent;
    public string OpenInBrowserAutomationName => $"Open post by {AuthorDisplayName} in browser";
    public string CopyLinkAutomationName => $"Copy link to post by {AuthorDisplayName}";

    /// <summary>What a screen reader announces for the list item: "Alice, 5 minutes ago: text, 2 images".</summary>
    public string AutomationName
    {
        get
        {
            var who = string.IsNullOrEmpty(RelativeTimeSpoken) ? AuthorDisplayName : $"{AuthorDisplayName}, {RelativeTimeSpoken}";
            var images = Images.Count switch
            {
                0 => string.Empty,
                1 => ", 1 image",
                var n => $", {n} images",
            };
            return $"{who}: {Content.ToPlainText(200)}{images}";
        }
    }

    public void UpdateTime(DateTimeOffset now)
    {
        RelativeTime = TimeText.Short(_item.Published, now, CultureInfo.CurrentCulture);
        RelativeTimeSpoken = TimeText.Spoken(_item.Published, now, CultureInfo.CurrentCulture);
        AbsoluteTime = TimeText.Absolute(_item.Published, now, CultureInfo.CurrentCulture);
    }

    // The URL comes from the feed, so only http(s) may be opened or copied: a post must never be
    // able to launch another protocol handler (file:, ms-*, javascript:, ...).
    private bool HasUrl() => Uri.TryCreate(_item.Url, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    [RelayCommand(CanExecute = nameof(HasUrl))]
    private async Task OpenInBrowserAsync(CancellationToken cancellationToken)
    {
        try
        {
            // CanExecute doesn't stop ExecuteAsync(), so the scheme check is repeated here.
            if (!HasUrl() || !await _links.OpenAsync(new Uri(_item.Url!), cancellationToken).ConfigureAwait(true))
            {
                _reportError("Couldn't open the post in your browser.");
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _reportError($"Couldn't open the post in your browser. {ex.Message}");
        }
    }

    [RelayCommand(CanExecute = nameof(HasUrl))]
    private void CopyLink()
    {
        try
        {
            _clipboard.SetText(_item.Url!);
        }
        catch (Exception ex)
        {
            _reportError($"Couldn't copy the link. {ex.Message}");
        }
    }
}