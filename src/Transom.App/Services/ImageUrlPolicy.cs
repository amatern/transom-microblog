namespace Transom.App.Services;

/// <summary>The one rule for what the UI may fetch or launch from feed-supplied URLs: absolute
/// http(s) only. Used by <c>CachedImage</c> (avatars and photos) and the link renderer, so a post
/// can't point the app at <c>file:</c>, UNC, <c>data:</c> or a protocol handler. WinUI-free so it
/// is unit-tested.</summary>
public static class ImageUrlPolicy
{
    /// <summary>True for a non-blank absolute http or https URL.</summary>
    public static bool IsHttpUrl(string? url)
        => !string.IsNullOrWhiteSpace(url)
            && Uri.TryCreate(url, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
}