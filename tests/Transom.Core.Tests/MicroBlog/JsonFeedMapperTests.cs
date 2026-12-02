using System.Text.Json;

using Transom.Core.MicroBlog;
using Transom.Core.Tests.Fixtures;

namespace Transom.Core.Tests.MicroBlog;

public class JsonFeedMapperTests
{
    private static Transom.Core.Models.TimelinePage Map(string fixture)
        => JsonFeedMapper.ToPage(JsonSerializer.Deserialize(FixtureFile.ReadText(fixture), TransomJsonContext.Default.JsonFeed));

    [Fact]
    public void RegularPage_MapsEveryField_InServerOrder()
    {
        var page = Map("timeline-page.json");

        Assert.Equal(new[] { "1003", "1002", "1001" }, page.Items.Select(i => i.Id));
        var first = page.Items[0];
        Assert.Equal("https://alice.example.blog/2026/09/27/morning-walk.html", first.Url);
        Assert.StartsWith("<p>Morning walk", first.ContentHtml);
        Assert.Equal(DateTimeOffset.Parse("2026-09-27T14:05:00+00:00"), first.Published);
        Assert.Equal("Alice Example", first.Author.Name);
        Assert.Equal("alice", first.Author.Username);
        Assert.Equal("https://avatars.example/alice.jpg", first.Author.AvatarUrl);
        Assert.Equal("Alice Example", first.Author.DisplayName);
    }

    // Review Focus #6 and #10: M1 crashed on exactly the empty-avatar shape; one bad item must
    // never take the whole page down with it.
    [Fact]
    public void OddItems_AreNormalizedNotFatal()
    {
        var page = Map("timeline-odd-items.json");

        Assert.Equal(new[] { "2005", "2004", "2003", "2002", "2001" }, page.Items.Select(i => i.Id));

        var dan = page.Items[0];
        Assert.Null(dan.Author.AvatarUrl);
        Assert.Equal("@dan", dan.Author.DisplayName);

        var erin = page.Items[1];
        Assert.Null(erin.Author.AvatarUrl);
        Assert.Null(erin.Author.Username);
        Assert.Equal("Erin", erin.Author.DisplayName);

        Assert.Equal("Unknown", page.Items[2].Author.DisplayName);

        var dateless = page.Items[3];
        Assert.Null(dateless.Published);
        Assert.Null(dateless.Url);
        Assert.Equal(string.Empty, dateless.ContentHtml);

        Assert.Null(page.Items[4].Author.AvatarUrl);
        Assert.Equal(DateTimeOffset.Parse("2026-09-27T07:00:00Z"), page.Items[4].Published);
    }

    [Theory]
    [InlineData("""{ "items": [] }""")]
    [InlineData("""{ }""")]
    [InlineData("""{ "items": null }""")]
    public void NoItems_IsAnEmptyPage(string json)
    {
        var page = JsonFeedMapper.ToPage(JsonSerializer.Deserialize(json, TransomJsonContext.Default.JsonFeed));

        Assert.Empty(page.Items);
    }

    [Fact]
    public void NullFeed_IsAnEmptyPage()
    {
        Assert.Empty(JsonFeedMapper.ToPage(null).Items);
    }
}