namespace Transom.App.Services;

/// <summary>Writes text to the clipboard (CLAUDE.md Rule 5).</summary>
public interface IClipboardService
{
    void SetText(string text);
}