using System.Net;
using System.Net.Http.Headers;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

using Transom.App.Services;
using Transom.App.Tests.TestDoubles;

namespace Transom.App.Tests.Services;

public sealed class DiskImageCacheTests : IDisposable
{
    private const string AvatarUrl = "https://avatars.example/alice.jpg";
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"transom-cache-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private static HttpResponseMessage Image(int bytes, string mediaType = "image/jpeg")
    {
        var content = new ByteArrayContent(new byte[bytes]);
        content.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
    }

    private DiskImageCache Build(StubHttpMessageHandler handler, long capacityBytes = DiskImageCache.DefaultCapacityBytes, TimeProvider? time = null)
        => new(new StubHttpClientFactory(handler), _folder, NullLogger<DiskImageCache>.Instance, time ?? TimeProvider.System, capacityBytes);

    [Fact]
    public async Task FirstRequest_Downloads_SecondIsServedFromDisk()
    {
        var handler = new StubHttpMessageHandler(_ => Task.FromResult(Image(10)));
        var cache = Build(handler);

        var first = await cache.GetLocalUriAsync(AvatarUrl, CancellationToken.None);
        var second = await cache.GetLocalUriAsync(AvatarUrl, CancellationToken.None);

        Assert.NotNull(first);
        Assert.Equal(first, second);
        Assert.True(File.Exists(new Uri(first).LocalPath));
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task AFreshInstance_FindsFilesAnEarlierOneCached()
    {
        var handler = new StubHttpMessageHandler(_ => Task.FromResult(Image(10)));
        await Build(handler).GetLocalUriAsync(AvatarUrl, CancellationToken.None);

        var again = await Build(handler).GetLocalUriAsync(AvatarUrl, CancellationToken.None);

        Assert.NotNull(again);
        Assert.Single(handler.Requests);
    }

    // Review Focus #9: Micro.blog's token must never go to an image host.
    [Fact]
    public async Task Download_SendsNoAuthorizationHeader()
    {
        var handler = new StubHttpMessageHandler(_ => Task.FromResult(Image(10)));

        await Build(handler).GetLocalUriAsync(AvatarUrl, CancellationToken.None);

        Assert.Null(Assert.Single(handler.Requests).Headers.Authorization);
    }

    // Review Focus #4: an image that 404s is "no image", never an exception.
    [Fact]
    public async Task NotFound_ReturnsNull_AndCachesNothing()
    {
        var handler = new StubHttpMessageHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)));

        var result = await Build(handler).GetLocalUriAsync(AvatarUrl, CancellationToken.None);

        Assert.Null(result);
        Assert.Empty(Directory.Exists(_folder) ? Directory.GetFiles(_folder) : Array.Empty<string>());
    }

    [Fact]
    public async Task NonImageContentType_ReturnsNull()
    {
        var handler = new StubHttpMessageHandler(_ => Task.FromResult(Image(10, "text/html")));

        Assert.Null(await Build(handler).GetLocalUriAsync(AvatarUrl, CancellationToken.None));
    }

    [Fact]
    public async Task NetworkFailure_ReturnsNull()
    {
        var handler = new StubHttpMessageHandler(_ => throw new HttpRequestException("No such host is known."));

        Assert.Null(await Build(handler).GetLocalUriAsync(AvatarUrl, CancellationToken.None));
    }

    // Review Focus #6: M1's crash shape. Also the security gate: only absolute http(s) URLs are
    // ever fetched. The stub answers every request with a valid image, so removing the scheme
    // check makes the file:/UNC/data:/ftp: cases fail (a request would be recorded).
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not a url")]
    [InlineData("file:///C:/Windows/win.ini")]
    [InlineData("FILE://server/share/a.jpg")]
    [InlineData(@"\\server\share\a.jpg")]
    [InlineData("//server/share/a.jpg")]
    [InlineData(@"C:\Windows\win.ini")]
    [InlineData("data:image/png;base64,AAAA")]
    [InlineData("ftp://host.example/a.jpg")]
    [InlineData("/relative/a.jpg")]
    [InlineData("avatars/alice.jpg")]
    public async Task NoUsableUrl_ReturnsNull_WithoutARequest(string? url)
    {
        var handler = new StubHttpMessageHandler(_ => Task.FromResult(Image(10)));

        Assert.Null(await Build(handler).GetLocalUriAsync(url, CancellationToken.None));
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData("http://img.example/a.jpg")]
    [InlineData("HTTPS://img.example/a.jpg")]
    public async Task HttpAndHttpsUrls_AreFetched(string url)
    {
        var handler = new StubHttpMessageHandler(_ => Task.FromResult(Image(10)));

        Assert.NotNull(await Build(handler).GetLocalUriAsync(url, CancellationToken.None));
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task ConcurrentRequestsForOneUrl_ShareOneDownload()
    {
        var release = new TaskCompletionSource();
        var handler = new StubHttpMessageHandler(async _ =>
        {
            await release.Task;
            return Image(10);
        });
        var cache = Build(handler);

        var a = cache.GetLocalUriAsync(AvatarUrl, CancellationToken.None);
        var b = cache.GetLocalUriAsync(AvatarUrl, CancellationToken.None);
        release.SetResult();

        Assert.Equal(await a, await b);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task OverCapacity_EvictsTheLeastRecentlyUsedFile()
    {
        // A fake clock, so the three files get distinct last-used times. With the real clock they
        // can tie, and a tie is broken by hash order, which would make this test flaky.
        var time = new FakeTimeProvider();
        var handler = new StubHttpMessageHandler(_ => Task.FromResult(Image(100)));
        var cache = Build(handler, capacityBytes: 250, time: time);

        var first = await cache.GetLocalUriAsync("https://img.example/1.jpg", CancellationToken.None);
        time.Advance(TimeSpan.FromSeconds(1));
        await cache.GetLocalUriAsync("https://img.example/2.jpg", CancellationToken.None);
        time.Advance(TimeSpan.FromSeconds(1));
        await cache.GetLocalUriAsync("https://img.example/3.jpg", CancellationToken.None);

        Assert.False(File.Exists(new Uri(first!).LocalPath));
        Assert.Equal(2, Directory.GetFiles(_folder).Length);
    }

    [Fact]
    public async Task CallerCancellation_Throws_ButTheSharedDownloadStillCompletesForOthers()
    {
        var release = new TaskCompletionSource();
        var handler = new StubHttpMessageHandler(async _ =>
        {
            await release.Task;
            return Image(10);
        });
        var cache = Build(handler);
        using var cts = new CancellationTokenSource();

        var cancelled = cache.GetLocalUriAsync(AvatarUrl, cts.Token);
        var other = cache.GetLocalUriAsync(AvatarUrl, CancellationToken.None);
        cts.Cancel();
        release.SetResult();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);
        Assert.NotNull(await other);
        Assert.Single(handler.Requests);
    }
}