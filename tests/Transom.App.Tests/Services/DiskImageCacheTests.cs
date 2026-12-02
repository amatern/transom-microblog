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

    [Fact]
    public async Task AlreadyCancelledCaller_Throws_AndStartsNoDownload()
    {
        var handler = new StubHttpMessageHandler(_ => Task.FromResult(Image(10)));
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Build(handler).GetLocalUriAsync(AvatarUrl, cts.Token));

        Assert.Empty(handler.Requests);
    }

    // Racing callers must not each start a download (GetOrAdd may run its factory several times).
    [Fact]
    public async Task ManyParallelCallersForOneUrl_MakeExactlyOneRequest_AndAllGetTheFile()
    {
        var gate = new TaskCompletionSource();
        var handler = new StubHttpMessageHandler(async _ =>
        {
            await gate.Task;
            return Image(10);
        });
        var cache = Build(handler);
        using var start = new ManualResetEventSlim(false);

        var callers = Enumerable.Range(0, 32)
            .Select(_ => Task.Run(() =>
            {
                start.Wait();
                return cache.GetLocalUriAsync(AvatarUrl, CancellationToken.None);
            }))
            .ToList();
        start.Set();
        await Task.Delay(200);
        gate.SetResult();

        var results = await Task.WhenAll(callers);

        Assert.All(results, r => Assert.NotNull(r));
        Assert.Single(results.Distinct());
        Assert.Single(handler.Requests);

        // A later caller is a plain cache hit, not another download.
        Assert.Equal(results[0], await cache.GetLocalUriAsync(AvatarUrl, CancellationToken.None));
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task BodyThatNeverCompletes_TimesOut_ReturnsNull_LeavesNoPartFile_AndALaterCallRetries()
    {
        var calls = 0;
        var handler = new StubHttpMessageHandler(_ =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                var hung = new StreamContent(new HangingStream());
                hung.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = hung });
            }

            return Task.FromResult(Image(10));
        });
        var cache = new DiskImageCache(new StubHttpClientFactory(handler), _folder, NullLogger<DiskImageCache>.Instance, TimeProvider.System, downloadTimeout: TimeSpan.FromMilliseconds(300));

        var first = await cache.GetLocalUriAsync(AvatarUrl, CancellationToken.None);

        Assert.Null(first);
        Assert.Empty(Directory.GetFiles(_folder, "*.part"));

        var second = await cache.GetLocalUriAsync(AvatarUrl, CancellationToken.None);

        Assert.NotNull(second);
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task EmptyBody_ReturnsNull_AndCachesNothing()
    {
        var handler = new StubHttpMessageHandler(_ => Task.FromResult(Image(0)));

        Assert.Null(await Build(handler).GetLocalUriAsync(AvatarUrl, CancellationToken.None));
        Assert.Empty(Directory.GetFiles(_folder));
    }

    [Fact]
    public async Task ZeroLengthCachedFile_IsAMiss_AndIsDownloadedAgain()
    {
        var handler = new StubHttpMessageHandler(_ => Task.FromResult(Image(10)));
        var first = await Build(handler).GetLocalUriAsync(AvatarUrl, CancellationToken.None);
        await File.WriteAllBytesAsync(new Uri(first!).LocalPath, []);

        var again = await Build(handler).GetLocalUriAsync(AvatarUrl, CancellationToken.None);

        Assert.NotNull(again);
        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal(10, new FileInfo(new Uri(again).LocalPath).Length);
    }

    // The UI may have a file open when it is evicted; that must not fail the fresh download.
    [Fact]
    public async Task EvictingALockedFile_DoesNotFailTheFreshDownload()
    {
        var time = new FakeTimeProvider();
        var handler = new StubHttpMessageHandler(_ => Task.FromResult(Image(100)));
        var cache = Build(handler, capacityBytes: 250, time: time);
        var first = await cache.GetLocalUriAsync("https://img.example/1.jpg", CancellationToken.None);
        time.Advance(TimeSpan.FromSeconds(1));
        await cache.GetLocalUriAsync("https://img.example/2.jpg", CancellationToken.None);
        time.Advance(TimeSpan.FromSeconds(1));

        string? third;
        using (new FileStream(new Uri(first!).LocalPath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            third = await cache.GetLocalUriAsync("https://img.example/3.jpg", CancellationToken.None);
        }

        Assert.NotNull(third);
        Assert.True(File.Exists(new Uri(third).LocalPath));
        Assert.True(File.Exists(new Uri(first!).LocalPath));

        // The locked file stayed in the index (oldest), so the next download evicts it.
        time.Advance(TimeSpan.FromSeconds(1));
        await cache.GetLocalUriAsync("https://img.example/4.jpg", CancellationToken.None);
        Assert.False(File.Exists(new Uri(first!).LocalPath));
    }

    // A locked leftover .part must not abort the startup scan and leave the index half-built.
    [Fact]
    public async Task StartupScan_SurvivesALockedFile_AndStillIndexesTheRest()
    {
        Directory.CreateDirectory(_folder);
        var older = Path.Combine(_folder, "aaaa.jpg");
        var newer = Path.Combine(_folder, "bbbb.jpg");
        await File.WriteAllBytesAsync(older, new byte[100]);
        await File.WriteAllBytesAsync(newer, new byte[100]);
        File.SetLastWriteTimeUtc(older, DateTime.UtcNow.AddDays(-2));
        File.SetLastWriteTimeUtc(newer, DateTime.UtcNow.AddDays(-1));
        var locked = Path.Combine(_folder, "cccc.part");
        using var hold = new FileStream(locked, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        var handler = new StubHttpMessageHandler(_ => Task.FromResult(Image(100)));

        var result = await Build(handler, capacityBytes: 250).GetLocalUriAsync(AvatarUrl, CancellationToken.None);

        Assert.NotNull(result);
        Assert.False(File.Exists(older));
        Assert.True(File.Exists(newer));
    }

    private sealed class HangingStream : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}