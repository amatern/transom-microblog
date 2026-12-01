using Microsoft.UI.Xaml;

namespace Transom.App.Spike;

/// <summary>Spike only. mode.txt in the spike folder picks what the app does at launch:
/// capture | converter | webview. A cold launch goes straight there.</summary>
internal static class SpikeLauncher
{
    public static string? ReadMode()
    {
        var path = Path.Combine(SpikePaths.Root, "mode.txt");
        return File.Exists(path) ? File.ReadAllText(path).Trim() : null;
    }

    public static async Task RunAsync(string mode, Action<Window> keep)
    {
        try
        {
            if (mode == "capture")
            {
                await SpikeCapture.RunAsync();
                Application.Current.Exit();
                return;
            }

            var parts = mode.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts[0] is "converter" or "webview")
            {
                var w = new SpikeWindow(parts[0], parts.Contains("bench"));
                keep(w);
                w.Activate();
                return;
            }

            throw new InvalidOperationException("unknown spike mode " + mode);
        }
        catch (Exception ex)
        {
            File.WriteAllText(Path.Combine(SpikePaths.Root, "launcher-error.txt"), ex.ToString());
            Application.Current.Exit();
        }
    }
}
