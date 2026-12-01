using System.Net;
using System.Text;

using Transom.Core.Credentials;
using Transom.Core.MicroBlog;
using Transom.Core.Models;
using Transom.Core.Providers.MicroBlog;
using Transom.Core.Tests.Http;

namespace Transom.Core.Tests.Providers;

public class MicroBlogTimelineProviderTests
{
    private const string AccountId = "test-account";

    private static (MicroBlogTimelineProvider Provider, FixtureHttpMessageHandler Handler) Build(string? token)
    {
        var handler = new FixtureHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{ "items": [] }""", Encoding.UTF8, "application/json"),
        });
        var store = new InMemoryCredentialStore();
        if (token is not null)
        {
            store.Save(AccountId, token);
        }

        var client = new TimelineClient(new HttpClient(handler) { BaseAddress = new Uri("https://micro.blog") });
        return (new MicroBlogTimelineProvider(client, store, AccountId), handler);
    }

    [Fact]
    public async Task Timeline_ReadsTheStoredToken_AndCallsTheTimelineEndpoint()
    {
        var (provider, handler) = Build("test-token");

        await provider.GetFeedAsync(FeedKind.Timeline, PageRequest.OlderThan("1001"), CancellationToken.None);

        Assert.Equal("/posts/timeline?count=40&before_id=1001", handler.LastRequest!.RequestUri!.PathAndQuery);
        Assert.Equal("test-token", handler.LastRequest.Headers.Authorization!.Parameter);
    }

    [Fact]
    public async Task NoStoredToken_ThrowsWithoutCallingTheNetwork()
    {
        var (provider, handler) = Build(token: null);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            provider.GetFeedAsync(FeedKind.Timeline, PageRequest.Newest(), CancellationToken.None));

        Assert.Null(handler.LastRequest);
    }
}