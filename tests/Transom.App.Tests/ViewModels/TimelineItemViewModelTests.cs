using Transom.App.Tests.TestDoubles;
using Transom.App.ViewModels;
using Transom.Core.Models;

namespace Transom.App.Tests.ViewModels;

public class TimelineItemViewModelTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 27, 12, 5, 0, TimeSpan.Zero);

    private static TimelineItemViewModel Build(
        string html = "<p>Hello world</p>",
        TimelineAuthor? author = null,
        string? url = "https://alice.example.blog/1",
        FakeLinkOpener? links = null,
        FakeClipboardService? clipboard = null,
        List<string>? errors = null)
        => new(
            new TimelineItem("1", url, html, new DateTimeOffset(2026, 9, 27, 12, 0, 0, TimeSpan.Zero), author ?? new TimelineAuthor("Alice Example", "alice", null, null)),
            Now, links ?? new FakeLinkOpener(), clipboard ?? new FakeClipboardService(), message => (errors ?? []).Add(message));

    [Fact]
    public void Header_AndAccessibleName()
    {
        var item = Build("<p>Hello <b>world</b></p><img src=\"https://x.example/a.jpg\" alt=\"A\"><img src=\"https://x.example/b.jpg\">");

        Assert.Equal("Alice Example", item.AuthorDisplayName);
        Assert.Equal("@alice", item.AuthorHandle);
        Assert.Equal("5m", item.RelativeTime);
        Assert.Equal("Alice Example, 5 minutes ago: Hello world, 2 images", item.AutomationName);
        Assert.Equal(2, item.Images.Count);
        Assert.Equal("Image 2 of 2: No description. Open full size", item.Images[1].AutomationName);
    }

    // Review Focus #6.
    [Fact]
    public void NoAvatar_NoName_StillHasAHeader()
    {
        var item = Build(author: new TimelineAuthor(null, null, null, null));

        Assert.Null(item.AvatarUrl);
        Assert.Equal("Unknown", item.AuthorDisplayName);
        Assert.Equal(string.Empty, item.AuthorHandle);
    }

    [Fact]
    public void UpdateTime_RefreshesTheRelativeTime_AndTheAccessibleName()
    {
        var item = Build();
        var changed = new List<string?>();
        item.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        item.UpdateTime(Now.AddHours(2));

        Assert.Equal("2h", item.RelativeTime);
        Assert.Contains(nameof(TimelineItemViewModel.AutomationName), changed);
    }

    [Fact]
    public async Task OpenInBrowser_OpensThePostUrl()
    {
        var links = new FakeLinkOpener();
        var item = Build(links: links);

        await item.OpenInBrowserCommand.ExecuteAsync(null);

        Assert.Equal(new Uri("https://alice.example.blog/1"), Assert.Single(links.Opened));
    }

    [Fact]
    public async Task OpenInBrowser_Throwing_ReportsInsteadOfCrashing()
    {
        var errors = new List<string>();
        var item = Build(links: new FakeLinkOpener { Throw = new InvalidOperationException("No handler") }, errors: errors);

        await item.OpenInBrowserCommand.ExecuteAsync(null);

        Assert.StartsWith("Couldn't open the post in your browser.", Assert.Single(errors));
    }

    [Fact]
    public void NoUrl_DisablesOpenAndCopy()
    {
        var item = Build(url: null);

        Assert.False(item.OpenInBrowserCommand.CanExecute(null));
        Assert.False(item.CopyLinkCommand.CanExecute(null));
    }

    [Fact]
    public void CopyLink_PutsTheUrlOnTheClipboard_AndReportsFailure()
    {
        var clipboard = new FakeClipboardService();
        Build(clipboard: clipboard).CopyLinkCommand.Execute(null);
        Assert.Equal("https://alice.example.blog/1", clipboard.Text);

        var errors = new List<string>();
        Build(clipboard: new FakeClipboardService { Throw = new InvalidOperationException("Clipboard busy") }, errors: errors).CopyLinkCommand.Execute(null);
        Assert.StartsWith("Couldn't copy the link.", Assert.Single(errors));
    }

    [Fact]
    public void UnsupportedContent_ShowsTheNotice()
    {
        Assert.True(Build("<p>Watch</p><iframe src=\"https://v.example/\"></iframe>").ShowUnsupportedContentNotice);
    }

    // The URL comes from the feed: nothing but http(s) may be launched.
    [Theory]
    [InlineData("file:///C:/Windows/System32/calc.exe")]
    [InlineData("javascript:alert(1)")]
    [InlineData("ms-settings:privacy")]
    [InlineData(@"\\server\share\x")]
    [InlineData("not a url")]
    public async Task NonHttpUrl_CannotBeOpenedOrCopied(string url)
    {
        var links = new FakeLinkOpener();
        var item = Build(url: url, links: links);

        Assert.False(item.OpenInBrowserCommand.CanExecute(null));
        Assert.False(item.CopyLinkCommand.CanExecute(null));
        await item.OpenInBrowserCommand.ExecuteAsync(null);
        Assert.Empty(links.Opened);
    }
}