namespace Transom.App.Services;

/// <summary>Opens a URL in the default browser. An interface so view models stay WinUI-free and
/// testable (CLAUDE.md Rule 5).</summary>
public interface ILinkOpener
{
    /// <summary>False when Windows couldn't launch it.</summary>
    Task<bool> OpenAsync(Uri uri, CancellationToken cancellationToken);
}