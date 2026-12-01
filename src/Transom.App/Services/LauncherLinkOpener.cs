using Windows.System;

namespace Transom.App.Services;

public sealed class LauncherLinkOpener : ILinkOpener
{
    public async Task<bool> OpenAsync(Uri uri, CancellationToken cancellationToken)
        => await Launcher.LaunchUriAsync(uri).AsTask(cancellationToken);
}