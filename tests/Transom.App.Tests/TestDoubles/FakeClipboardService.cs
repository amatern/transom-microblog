using Transom.App.Services;

namespace Transom.App.Tests.TestDoubles;

internal sealed class FakeClipboardService : IClipboardService
{
    public string? Text { get; private set; }
    public Exception? Throw { get; set; }

    public void SetText(string text)
    {
        if (Throw is not null)
        {
            throw Throw;
        }

        Text = text;
    }
}