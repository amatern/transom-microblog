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

    /// <summary>Upper bound for one whole download (headers and body).</summary>
    public static readonly TimeSpan DefaultDownloadTimeout = TimeSpan.FromSeconds(60);

    private const long MaxFileBytes = 20L * 1024 * 1024;

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly string _folder;
    private readonly ILogger<DiskImageCache> _logger;
    private readonly TimeProvider _time;
    private readonly long _capacityBytes;
    private readonly TimeSpan _downloadTimeout;
    private readonly LruCacheIndex _index = new();
    private readonly SemaphoreSlim _indexLock = new(1, 1);
    private readonly ConcurrentDictionary<string, Lazy<Task<string?>>> _inFlight = new(StringComparer.Ordinal);
    private bool _indexLoaded;

    /// <summary>Creates a cache over <paramref name="folder"/>.</summary>
    /// <param name="httpClientFactory">Source of the token-free <see cref="HttpClientName"/> client.</param>
    /// <param name="folder">Cache folder.</param>
    /// <param name="logger">Logger for download and cache failures.</param>
    /// <param name="time">Clock for last-used times.</param>
    /// <param name="capacityBytes">LRU size cap.</param>
    /// <param name="downloadTimeout">Upper bound for one whole download, headers and body
    /// (default <see cref="DefaultDownloadTimeout"/>).</param>
    public DiskImageCache(IHttpClientFactory httpClientFactory, string folder, ILogger<DiskImageCache> logger, TimeProvider time, long capacityBytes = DefaultCapacityBytes, TimeSpan? downloadTimeout = null)
    {
        _httpClientFactory = httpClientFactory;
        _folder = folder;
        _logger = logger;
        _time = time;
        _capacityBytes = capacityBytes;
        _downloadTimeout = downloadTimeout ?? DefaultDownloadTimeout;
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

        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<string?>(cancellationToken);
        }

        var key = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(uri.AbsoluteUri)));

        // One download per URL, shared by every caller. Only the Lazy that wins GetOrAdd is ever
        // evaluated (ExecutionAndPublication), so racing callers cannot start a second download.
        // The download deliberately runs on its own token with a total timeout, not on any
        // caller's (the one exception to CLAUDE.md Rule 4 in this milestone): one recycled
        // container cancelling mustn't cancel the download another container is waiting for.
        // Each caller waits with its own token instead.
        var entry = _inFlight.GetOrAdd(key, _ => NewDownload(uri, key));
        return entry.Value.WaitAsync(cancellationToken);
    }

    private Lazy<Task<string?>> NewDownload(Uri uri, string key)
    {
        Lazy<Task<string?>>? self = null;

        // Task.Run: never scan folders or touch files on the caller's SynchronizationContext.
        self = new Lazy<Task<string?>>(
            () => Task.Run(() => DownloadAsync(uri, key, self!)),
            LazyThreadSafetyMode.ExecutionAndPublication);
        return self;
    }

    private async Task<string?> DownloadAsync(Uri uri, string key, Lazy<Task<string?>> self)
    {
        try
        {
            using var timeout = new CancellationTokenSource(_downloadTimeout);
            return await FetchAsync(uri, key, timeout.Token).ConfigureAwait(false);
        }
        finally
        {
            // Remove only our own entry, never a newer one for the same key.
            _inFlight.TryRemove(new KeyValuePair<string, Lazy<Task<string?>>>(key, self));
        }
    }

    private async Task<string?> FetchAsync(Uri uri, string key, CancellationToken cancellationToken)
    {
        string? partial = null;
        try
        {
            await _indexLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                EnsureIndexLoaded();
                if (FindCached(key) is { } cached)
                {
                    try
                    {
                        File.SetLastWriteTimeUtc(cached, _time.GetUtcNow().UtcDateTime);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        _logger.LogWarning(ex, "Couldn't update last-used time of cached image {Url}", uri);
                    }

                    _index.Touch(key, new FileInfo(cached).Length, _time.GetUtcNow());
                    return new Uri(cached).AbsoluteUri;
                }
            }
            finally
            {
                _indexLock.Release();
            }

            using var client = _httpClientFactory.CreateClient(HttpClientName);
            using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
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
            partial = path + ".part";
            long total = 0;
            await using (var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
            await using (var target = File.Create(partial))
            {
                var buffer = new byte[81920];
                int read;
                while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    total += read;
                    if (total > MaxFileBytes)
                    {
                        throw new InvalidDataException("Image exceeds the size limit.");
                    }

                    await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                }
            }

            if (total == 0)
            {
                _logger.LogWarning("Image {Url} had an empty body", uri);
                return null;
            }

            File.Move(partial, path, overwrite: true);
            partial = null;
            await RecordAndEvictAsync(key, path, cancellationToken).ConfigureAwait(false);
            return new Uri(path).AbsoluteUri;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning("Caching image {Url} timed out after {Timeout}", uri, _downloadTimeout);
            return null;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Couldn't cache image {Url}", uri);
            return null;
        }
        finally
        {
            DeleteQuietly(partial);
        }
    }

    private async Task RecordAndEvictAsync(string key, string path, CancellationToken cancellationToken)
    {
        await _indexLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _index.Touch(key, new FileInfo(path).Length, _time.GetUtcNow());
            foreach (var evicted in _index.EvictToFit(_capacityBytes))
            {
                // A failed delete (e.g. the UI has the file open) must never fail the fresh
                // download. Keep the entry in the index, oldest, so the next pass retries it.
                try
                {
                    if (FindCached(evicted) is { } file)
                    {
                        var size = new FileInfo(file).Length;
                        try
                        {
                            File.Delete(file);
                        }
                        catch
                        {
                            _index.Touch(evicted, size, DateTimeOffset.MinValue);
                            throw;
                        }
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Couldn't evict cached image {Key}", evicted);
                }
            }
        }
        finally
        {
            _indexLock.Release();
        }
    }

    // Caller holds _indexLock. A scan that can't enumerate the folder is retried next time rather
    // than leaving a partial index for the whole session.
    private void EnsureIndexLoaded()
    {
        if (_indexLoaded)
        {
            return;
        }

        if (!Directory.Exists(_folder))
        {
            _indexLoaded = true;
            return;
        }

        try
        {
            foreach (var file in new DirectoryInfo(_folder).EnumerateFiles())
            {
                try
                {
                    if (file.Extension == ".part" || file.Length == 0)
                    {
                        file.Delete();
                        continue;
                    }

                    _index.Touch(Path.GetFileNameWithoutExtension(file.Name), file.Length, file.LastWriteTimeUtc);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Couldn't scan cached file {File}", file.Name);
                }
            }

            _indexLoaded = true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Couldn't scan the image cache folder; will retry");
        }
    }

    // Caller holds _indexLock. A zero-length file is a miss (and is removed), never a cached image.
    private string? FindCached(string key)
    {
        if (!Directory.Exists(_folder))
        {
            return null;
        }

        foreach (var file in Directory.EnumerateFiles(_folder, key + ".*"))
        {
            if (file.EndsWith(".part", StringComparison.Ordinal))
            {
                continue;
            }

            if (new FileInfo(file).Length == 0)
            {
                DeleteQuietly(file);
                _index.Remove(key);
                continue;
            }

            return file;
        }

        return null;
    }

    private void DeleteQuietly(string? path)
    {
        if (path is null)
        {
            return;
        }

        try
        {
            File.Delete(path);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Couldn't delete {File}", Path.GetFileName(path));
        }
    }

    private static string? ExtensionFor(string? mediaType) => mediaType?.ToLowerInvariant() switch
    {
        "image/jpeg" or "image/jpg" => ".jpg",
        "image/png" => ".png",
        "image/gif" => ".gif",
        "image/webp" => ".webp",
        _ => null,
    };
}