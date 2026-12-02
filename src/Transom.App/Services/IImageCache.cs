namespace Transom.App.Services;

/// <summary>Avatars and photos, cached on disk (SPEC.md §8).</summary>
public interface IImageCache
{
    /// <summary>A <c>file:///</c> URI for the image at <paramref name="url"/>, downloading it if
    /// needed; null when there's no usable image (no URL, not absolute http(s), 404, not an image,
    /// offline). Never throws for those. Only cancellation of <paramref name="cancellationToken"/>
    /// throws.</summary>
    Task<string?> GetLocalUriAsync(string? url, CancellationToken cancellationToken);
}