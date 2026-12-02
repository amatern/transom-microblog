using System.Net;
using System.Net.Http.Headers;
using System.Text;

using Transom.Core.MicroBlog;
using Transom.Core.Models;
using Transom.Core.Tests.Fixtures;
using Transom.Core.Tests.Http;

namespace Transom.Core.Tests.MicroBlog;

public class TimelineClientTests
{
    private const string TimelinePath = "/posts/timeline";

    private static TimelineClient Build(HttpMessageHandler handler)
        => new(new HttpClient(handler) { BaseAddress = new Uri("https://micro.blog") });

    private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK)
        => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    [Fact]
    public async Task Newest_RequestsCountOnly_WithBearerToken()
    {
        var handler = new FixtureHttpMessageHandler(_ => Json(FixtureFile.ReadText("timeline-page.json")));

        var page = await Build(handler).GetFeedAsync("test-token", TimelinePath, PageRequest.Newest(), CancellationToken.None);

        Assert.Equal(3, page.Items.Count);
        Assert.Equal(HttpMethod.Get, handler.LastRequest!.Method);
        Assert.Equal("https://micro.blog/posts/timeline?count=40", handler.LastRequest.RequestUri!.AbsoluteUri);
        Assert.Equal("Bearer", handler.LastRequest.Headers.Authorization!.Scheme);
        Assert.Equal("test-token", handler.LastRequest.Headers.Authorization.Parameter);
    }

    [Fact]
    public async Task OlderThan_SendsBeforeId()
    {
        var handler = new FixtureHttpMessageHandler(_ => Json("""{ "items": [] }"""));

        await Build(handler).GetFeedAsync("test-token", TimelinePath, PageRequest.OlderThan("1001"), CancellationToken.None);

        Assert.Equal("https://micro.blog/posts/timeline?count=40&before_id=1001", handler.LastRequest!.RequestUri!.AbsoluteUri);
    }

    [Fact]
    public async Task NewerThan_SendsSinceId_Escaped()
    {
        var handler = new FixtureHttpMessageHandler(_ => Json("""{ "items": [] }"""));

        await Build(handler).GetFeedAsync("test-token", TimelinePath, PageRequest.NewerThan("a b&c", count: 10), CancellationToken.None);

        Assert.Equal("https://micro.blog/posts/timeline?count=10&since_id=a%20b%26c", handler.LastRequest!.RequestUri!.AbsoluteUri);
    }

    [Fact]
    public async Task Unauthorized_ThrowsWithStatus()
    {
        var handler = new FixtureHttpMessageHandler(_ => Json(FixtureFile.ReadText("error-401.json"), HttpStatusCode.Unauthorized));

        var ex = await Assert.ThrowsAsync<MicropubException>(() =>
            Build(handler).GetFeedAsync("test-token", TimelinePath, PageRequest.Newest(), CancellationToken.None));

        Assert.Equal(HttpStatusCode.Unauthorized, ex.StatusCode);
    }

    // Review Focus #8: SPEC §6.4 back-off needs the server's own Retry-After.
    [Fact]
    public async Task TooManyRequests_CarriesRetryAfter()
    {
        var handler = new FixtureHttpMessageHandler(_ =>
        {
            var response = Json("{}", HttpStatusCode.TooManyRequests);
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(120));
            return response;
        });

        var ex = await Assert.ThrowsAsync<MicropubException>(() =>
            Build(handler).GetFeedAsync("test-token", TimelinePath, PageRequest.Newest(), CancellationToken.None));

        Assert.Equal(HttpStatusCode.TooManyRequests, ex.StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(120), ex.RetryAfter);
    }

    // Review Focus #10.
    [Fact]
    public async Task MalformedJson_ThrowsMicropubException()
    {
        var handler = new FixtureHttpMessageHandler(_ => Json("{ this is not json"));

        var ex = await Assert.ThrowsAsync<MicropubException>(() =>
            Build(handler).GetFeedAsync("test-token", TimelinePath, PageRequest.Newest(), CancellationToken.None));

        Assert.Equal(HttpStatusCode.OK, ex.StatusCode);
        Assert.IsAssignableFrom<System.Text.Json.JsonException>(ex.InnerException);
    }

    [Fact]
    public async Task Offline_ThrowsMicropubException_WithNoStatus()
    {
        var handler = new ThrowingHttpMessageHandler(() => new HttpRequestException("No such host is known."));

        var ex = await Assert.ThrowsAsync<MicropubException>(() =>
            Build(handler).GetFeedAsync("test-token", TimelinePath, PageRequest.Newest(), CancellationToken.None));

        Assert.Null(ex.StatusCode);
    }

    [Fact]
    public async Task CallerCancellation_PropagatesAsCancellation_NotAsOffline()
    {
        var handler = new FixtureHttpMessageHandler(_ => Json("""{ "items": [] }"""));
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Build(handler).GetFeedAsync("test-token", TimelinePath, PageRequest.Newest(), cts.Token));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void PageRequest_RejectsNonPositiveCount(int count)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PageRequest.Newest(count));
    }
}