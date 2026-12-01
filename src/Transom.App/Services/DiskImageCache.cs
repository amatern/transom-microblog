using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

using Microsoft.Extensions.Logging;

using Transom.Core.Caching;

namespace Transom.App.Services;

/// <summary>
/// <see cref="IImageCache"/> over a folder (SPEC.md §8: <c>LocalCacheFolder</c>, 200 MB, LRU).
/// Files are named by the SHA-256 of the URL. Downloads go through the <see cref="HttpClientName"/>
/// client, which carries no Authorization header, so the Micro.blog token never reaches an image
/// host. Only absolute http(s) URLs are fetched. Failures are logged as warnings and read as "no
/// image"; the UI shows a placeholder.
/// </summary>
public sealed class DiskImageCache : IImageCache
{
    /// <summary>Named <see cref="HttpClient"/> for image downloads.</summary>
    public const string HttpClientName = "images";

    /// <summary>SPEC.md §8's cap.</summary>
    public const long DefaultCapacityBytes = 200L * 1024 * 1024;

    private const long MaxFileBytes = 20L * 1024 * 1024;

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly string _folder;
    private readonly ILogger<DiskImageCache> _logger;
    private readonly TimeProvider _time;
    private readonly long _capacityBytes;
    private readonly LruCacheIndex _index = new();
    private readonly SemaphoreSlim _indexLock = new(1, 1);
    private readonly ConcurrentDictionary<string, Task<string?>> _inFlight = new(StringComparer.Ordinal);
    private bool _indexLoaded;

    /// <summary>Creates a cache over <paramref name="folder"/>.</summary>
    public DiskImageCache(IHttpClientFactory httpClientFactory, string folder, ILogger<DiskImageCache> logger, TimeProvider time, long capacityBytes = DefaultCapacityBytes)
    {
        _httpClientFactory = httpClientFactory;
        _folder = folder;
        _logger = logger;
        _time = time;
        _capacityBytes = capacityBytes;
    }

    /// <inheritdoc />
    public Task<string?> GetLocalUriAsync(string? url, CancellationToken cancellationToken)
    {
        // Security gate: nothing but an absolute http(s) URL is ever fetched. A feed could
        // otherwise point us at file:, UNC (NTLM credential leak) or other schemes.
        if (string.IsNullOrWhiteSpace(url)
            || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return Task.FromResult<string?>(null);
        }

        var key = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(uri.AbsoluteUri)));

        // One download per URL, shared by every caller. It deliberately runs on CancellationToken.None
        // (the one exception to CLAUDE.md Rule 4 in this milestone): one recycled container
        // cancelling mustn't cancel the download another container is waiting for. Each caller
        // waits with its own token instead.
        var shared = _inFlight.GetOrAdd(key, k => FetchAndForgetAsync(uri, k));
        return shared.WaitAsync(cancellationToken);
    }

    private async Task<string?> FetchAndForgetAsync(Uri uri, string key)
    {
        try
        {
            return await FetchAsync(uri, key).ConfigureAwait(false);
        }
        finally
        {
            _inFlight.TryRemove(key, out _);
        }
    }

    private async Task<string?> FetchAsync(Uri uri, string key)
    {
        // Keep: makes the GetOrAdd factory return a not-yet-started task instead of downloading
        // inside GetOrAdd (which can run the factory once per racing caller).
        await Task.Yield();
        try
        {
            await _indexLock.WaitAsync(CancellationToken.None).ConfigureAwait(false);
            try
            {
                LoadIndexOnce();
                if (FindCached(key) is { } cached)
                {
                    File.SetLastWriteTimeUtc(cached, _time.GetUtcNow().UtcDateTime);
                    _index.Touch(key, new FileInfo(cached).Length, _time.GetUtcNow());
                    return new Uri(cached).AbsoluteUri;
                }
            }
            finally
            {
                _indexLock.Release();
            }

            using var client = _httpClientFactory.CreateClient(HttpClientName);
            using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, CancellationToken.None).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Image {Url} returned {Status}", uri, (int)response.StatusCode);
                return null;
            }

            var extension = ExtensionFor(response.Content.Headers.ContentType?.MediaType);
            if (extension is null || response.Content.Headers.ContentLength > MaxFileBytes)
            {
                _logger.LogWarning("Image {Url} is not a supported image or is too large", uri);
                return null;
            }

            Directory.CreateDirectory(_folder);
            var path = Path.Combine(_folder, key + extension);
            var partial = path + ".part";
            await using (var source = await response.Content.ReadAsStreamAsync(CancellationToken.None).ConfigureAwait(false))
            await using (var target = File.Create(partial))
            {
                var buffer = new byte[81920];
                long total = 0;
                int read;
                while ((read = await source.ReadAsync(buffer, CancellationToken.None).ConfigureAwait(false)) > 0)
                {
                    total += read;
                    if (total > MaxFileBytes)
                    {
                        throw new InvalidDataException("Image exceeds the size limit.");
                    }

                    await target.WriteAsync(buffer.AsMemory(0, read), CancellationToken.None).ConfigureAwait(false);
                }
            }

            File.Move(partial, path, overwrite: true);
            await RecordAndEvictAsync(key, path).ConfigureAwait(false);
            return new Uri(path).AbsoluteUri;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Couldn't cache image {Url}", uri);
            return null;
        }
    }

    private async Task RecordAndEvictAsync(string key, string path)
    {
        await _indexLock.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            _index.Touch(key, new FileInfo(path).Length, _time.GetUtcNow());
            foreach (var evicted in _index.EvictToFit(_capacityBytes))
            {
                if (FindCached(evicted) is { } file)
                {
                    File.Delete(file);
                }
            }
        }
        finally
        {
            _indexLock.Release();
        }
    }

    // Caller holds _indexLock.
    private void LoadIndexOnce()
    {
        if (_indexLoaded)
        {
            return;
        }

        _indexLoaded = true;
        if (!Directory.Exists(_folder))
        {
            return;
        }

        foreach (var file in new DirectoryInfo(_folder).EnumerateFiles())
        {
            if (file.Extension == ".part")
            {
                file.Delete();
                continue;
            }

            _index.Touch(Path.GetFileNameWithoutExtension(file.Name), file.Length, file.LastWriteTimeUtc);
        }
    }

    private string? FindCached(string key)
        => Directory.Exists(_folder) ? Directory.EnumerateFiles(_folder, key + ".*").FirstOrDefault(f => !f.EndsWith(".part", StringComparison.Ordinal)) : null;

    private static string? ExtensionFor(string? mediaType) => mediaType?.ToLowerInvariant() switch
    {
        "image/jpeg" or "image/jpg" => ".jpg",
        "image/png" => ".png",
        "image/gif" => ".gif",
        "image/webp" => ".webp",
        _ => null,
    };
}