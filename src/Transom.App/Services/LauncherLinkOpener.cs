using Windows.System;

namespace Transom.App.Services;

public sealed class LauncherLinkOpener : ILinkOpener
{
    /// <summary>Opens http(s) links only; any other scheme returns false without launching.</summary>
    public async Task<bool> OpenAsync(Uri uri, CancellationToken cancellationToken)
        => uri.IsAbsoluteUri && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            && await Launcher.LaunchUriAsync(uri).AsTask(cancellationToken);
}