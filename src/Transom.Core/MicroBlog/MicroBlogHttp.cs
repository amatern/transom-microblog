namespace Transom.Core.MicroBlog;

/// <summary>Sending shared by every Micro.blog client.</summary>
internal static class MicroBlogHttp
{
    /// <summary>
    /// Sends the request and translates connectivity failures (no route to host, DNS failure,
    /// timeout) into <see cref="MicropubException"/> with a null <c>StatusCode</c>, so callers only
    /// ever handle one exception type for Micro.blog failures instead of also having to catch
    /// <see cref="HttpRequestException"/>/<see cref="TaskCanceledException"/> separately. A
    /// <see cref="TaskCanceledException"/> caused by the caller's own
    /// <paramref name="cancellationToken"/> is left alone: that is a deliberate cancellation, not a
    /// failure to report.
    /// </summary>
    public static async Task<HttpResponseMessage> SendAsync(HttpClient httpClient, HttpRequestMessage request, CancellationToken cancellationToken)
    {
        try
        {
            return await httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new MicropubException(null, ex.Message, ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new MicropubException(null, "The request timed out.", ex);
        }
    }
}