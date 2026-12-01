using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;

using Transom.Core.Models;

namespace Transom.Core.MicroBlog;

/// <summary>Client for Micro.blog's JSON API feeds (SPEC.md §6.3). Takes the feed path so M4's
/// mentions/discover/bookmarks/user feeds reuse it unchanged.</summary>
public sealed class TimelineClient
{
    private readonly HttpClient _httpClient;

    /// <summary>Creates a client over an <see cref="HttpClient"/> whose base address is
    /// <c>https://micro.blog</c>.</summary>
    public TimelineClient(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    /// <summary>Fetches one page of the feed at <paramref name="path"/> (e.g. <c>/posts/timeline</c>).</summary>
    /// <exception cref="MicropubException">The server rejected the request, the response wasn't a
    /// readable feed, or the server couldn't be reached (null <c>StatusCode</c>).</exception>
    public async Task<TimelinePage> GetFeedAsync(string token, string path, PageRequest page, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, BuildPathAndQuery(path, page));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var response = await MicroBlogHttp.SendAsync(_httpClient, request, cancellationToken).ConfigureAwait(false);
        await MicropubClient.ThrowIfErrorAsync(response, cancellationToken).ConfigureAwait(false);

        JsonFeed? feed;
        try
        {
            var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            feed = await JsonSerializer.DeserializeAsync(stream, TransomJsonContext.Default.JsonFeed, cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException ex)
        {
            throw new MicropubException(response.StatusCode, "Micro.blog sent a timeline Transom couldn't read.", ex);
        }

        return JsonFeedMapper.ToPage(feed);
    }

    private static string BuildPathAndQuery(string path, PageRequest page)
    {
        var query = $"count={page.Count.ToString(CultureInfo.InvariantCulture)}";
        if (page.BeforeId is { } beforeId)
        {
            query += $"&before_id={Uri.EscapeDataString(beforeId)}";
        }
        if (page.SinceId is { } sinceId)
        {
            query += $"&since_id={Uri.EscapeDataString(sinceId)}";
        }

        return $"{path}?{query}";
    }
}