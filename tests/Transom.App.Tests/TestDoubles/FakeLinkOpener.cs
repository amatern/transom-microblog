using Transom.App.Services;

namespace Transom.App.Tests.TestDoubles;

internal sealed class FakeLinkOpener : ILinkOpener
{
    public List<Uri> Opened { get; } = [];
    public bool Result { get; set; } = true;
    public Exception? Throw { get; set; }

    public Task<bool> OpenAsync(Uri uri, CancellationToken cancellationToken)
    {
        if (Throw is not null)
        {
            throw Throw;
        }

        Opened.Add(uri);
        return Task.FromResult(Result);
    }
}