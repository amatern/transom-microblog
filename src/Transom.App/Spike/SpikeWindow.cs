using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;

using Windows.System;

namespace Transom.App.Spike;

/// <summary>Spike only, never merged. mode.txt: "converter" or "webview", plus "bench" to run the
/// scripted measurement and exit. Both renderers show the same items, from the captured files.</summary>
internal sealed class SpikeWindow : Window
{
    private const double ScrollPxPerSecond = 2000;
    private const int ScrollSeconds = 12;

    private readonly string _renderer;
    private readonly bool _bench;
    private readonly List<SpikeItem> _items = SpikeData.Load();
    private readonly List<string> _results = [];
    private readonly TaskCompletionSource _rendered = new();
    private readonly TaskCompletionSource<string> _webScrollDone = new();
    private ListView? _list;
    private Microsoft.UI.Xaml.Controls.WebView2? _web;

    public SpikeWindow(string renderer, bool bench)
    {
        _renderer = renderer;
        _bench = bench;
        Title = "Transom spike: " + renderer;
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1000, 900));
        Content = renderer == "converter" ? BuildConverter() : BuildWebView();
        Activated += OnFirstActivated;
    }

    private bool _started;

    private void OnFirstActivated(object sender, WindowActivatedEventArgs e)
    {
        if (_started)
        {
            return;
        }

        _started = true;
        _ = RunAsync();
    }

    private async Task RunAsync()
    {
        try
        {
            await _rendered.Task;
            Record("firstItem", "ms", SinceStart());
            if (!_bench)
            {
                return;
            }

            await Task.Delay(5000);
            await Measure("afterLoad");
            if (_renderer == "converter")
            {
                await ScrollConverter();
            }
            else
            {
                _web!.CoreWebView2.PostWebMessageAsString("bench");
                var json = await _webScrollDone.Task;
                var halves = json.Split('|');
                Record("fpsPerSecond", "list", halves[0]);
                Record("offsetPerSecond", "list", halves[1]);
            }

            await Task.Delay(2000);
            await Measure("afterScrollToBottom");
            if (_renderer == "converter")
            {
                _list!.ScrollIntoView(_items[0]);
                var sv = FindScrollViewer(_list)!;
                sv.ChangeView(null, 0, null, true);
            }
            else
            {
                _web!.CoreWebView2.PostWebMessageAsString("top");
            }

            await Task.Delay(3000);
            await Measure("afterScrollToTop");
            Record("itemCount", "n", _items.Count.ToString(CultureInfo.InvariantCulture));
        }
        catch (Exception ex)
        {
            Record("error", "text", ex.GetType().Name + ": " + ex.Message);
        }
        finally
        {
            if (_bench)
            {
                Flush();
                Application.Current.Exit();
            }
        }
    }

    // ---- converter ----

    private UIElement BuildConverter()
    {
        var template = (DataTemplate)XamlReader.Load(
            "<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:l='using:Transom.App.Spike'><l:SpikeItemControl/></DataTemplate>");
        _list = new ListView
        {
            ItemsSource = _items,
            ItemTemplate = template,
            SelectionMode = ListViewSelectionMode.None,
            ItemsPanel = (ItemsPanelTemplate)XamlReader.Load(
                "<ItemsPanelTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'><ItemsStackPanel/></ItemsPanelTemplate>"),
        };
        _list.ContainerContentChanging += (_, args) =>
        {
            if (args.Phase == 0 && args.ItemContainer.ContentTemplateRoot is SpikeItemControl c && args.Item is SpikeItem item)
            {
                c.Bind(item);
                _rendered.TrySetResult();
            }
        };
        return _list;
    }

    private static ScrollViewer? FindScrollViewer(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is ScrollViewer sv)
            {
                return sv;
            }

            var found = FindScrollViewer(child);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    private async Task ScrollConverter()
    {
        var sv = FindScrollViewer(_list!)!;
        var frames = new int[ScrollSeconds + 1];
        var offsets = new double[ScrollSeconds + 1];
        var sw = Stopwatch.StartNew();
        var done = new TaskCompletionSource();
        void OnFrame(object? s, object e)
        {
            var t = sw.Elapsed.TotalSeconds;
            if (t >= ScrollSeconds)
            {
                CompositionTarget.Rendering -= OnFrame;
                done.TrySetResult();
                return;
            }

            frames[(int)t]++;
            offsets[(int)t] = sv.VerticalOffset;
            sv.ChangeView(null, t * ScrollPxPerSecond, null, true);
        }

        CompositionTarget.Rendering += OnFrame;
        await done.Task;
        Record("fpsPerSecond", "list", string.Join(",", frames.Take(ScrollSeconds)));
        Record("offsetPerSecond", "list", string.Join(",", offsets.Take(ScrollSeconds).Select(o => o.ToString("F0", CultureInfo.InvariantCulture))));
        Record("scrolledToOffsetPx", "px", sv.VerticalOffset.ToString("F0", CultureInfo.InvariantCulture));
        Record("scrollableHeightPx", "px", sv.ScrollableHeight.ToString("F0", CultureInfo.InvariantCulture));
    }

    // ---- webview ----

    private UIElement BuildWebView()
    {
        _web = new Microsoft.UI.Xaml.Controls.WebView2();
        _ = InitWebAsync();
        return _web;
    }

    private async Task InitWebAsync()
    {
        try
        {
            await _web!.EnsureCoreWebView2Async();
            var core = _web.CoreWebView2;
            core.Profile.PreferredColorScheme = Application.Current.RequestedTheme == ApplicationTheme.Dark
                ? Microsoft.Web.WebView2.Core.CoreWebView2PreferredColorScheme.Dark
                : Microsoft.Web.WebView2.Core.CoreWebView2PreferredColorScheme.Auto;
            core.NavigationStarting += (s, e) =>
            {
                // Only the initial NavigateToString document may load in the view; every link goes to the browser.
                if (e.Uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase) || e.Uri.StartsWith("about:", StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                e.Cancel = true;
                OpenIfWeb(e.Uri);
            };
            core.NewWindowRequested += (s, e) =>
            {
                e.Handled = true;
                OpenIfWeb(e.Uri);
            };
            core.WebMessageReceived += (_, e) =>
            {
                var msg = e.TryGetWebMessageAsString();
                if (msg == "rendered")
                {
                    _rendered.TrySetResult();
                }
                else if (msg.StartsWith("fps:", StringComparison.Ordinal))
                {
                    _webScrollDone.TrySetResult(msg[4..]);
                }
            };
            var html = BuildHtml();
            Record("documentBytes", "n", Encoding.UTF8.GetByteCount(html).ToString(CultureInfo.InvariantCulture));
            _web.NavigateToString(html);
        }
        catch (Exception ex)
        {
            Record("error", "text", "webview init: " + ex.Message);
            _rendered.TrySetException(ex);
        }
    }

    private static void OpenIfWeb(string uri)
    {
        if (Uri.TryCreate(uri, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps))
        {
            _ = Launcher.LaunchUriAsync(u);
        }
    }

    private string BuildHtml()
    {
        var nonce = Guid.NewGuid().ToString("N");
        var sb = new StringBuilder();
        sb.Append("<!doctype html><html><head><meta charset='utf-8'>");
        sb.Append($"<meta http-equiv='Content-Security-Policy' content=\"default-src 'none'; img-src https: data:; style-src 'unsafe-inline'; script-src 'nonce-{nonce}'\">");
        sb.Append("<meta name='color-scheme' content='light dark'><style>");
        sb.Append(":root{color-scheme:light dark} body{margin:0;font:14px 'Segoe UI Variable Text','Segoe UI',sans-serif;background:Canvas;color:CanvasText}");
        sb.Append("article{display:grid;grid-template-columns:40px 1fr;gap:12px;padding:10px 12px;border-bottom:1px solid color-mix(in srgb,CanvasText 15%,transparent)}");
        sb.Append(".av{width:40px;height:40px;border-radius:50%;background:#888;object-fit:cover}.name{font-weight:600;margin-bottom:4px}");
        sb.Append("p{margin:0 0 8px}img:not(.av){max-width:240px;max-height:160px;object-fit:cover;margin:4px 6px 0 0}blockquote{margin:0 0 8px 8px;padding-left:8px;border-left:3px solid gray;font-style:italic}");
        sb.Append("pre,code{font-family:Consolas,monospace}iframe,video,table{max-width:100%}a{color:LinkText}</style></head><body>");
        foreach (var it in _items)
        {
            var display = !string.IsNullOrWhiteSpace(it.Name) ? it.Name : !string.IsNullOrWhiteSpace(it.Username) ? "@" + it.Username : "Unknown";
            sb.Append("<article>");
            sb.Append(it.Avatar is null ? "<div class='av'></div>" : $"<img class='av' loading='lazy' alt='' src='{WebUtility.HtmlEncode(it.Avatar)}'>");
            sb.Append($"<div><div class='name'>{WebUtility.HtmlEncode(display)} <span style='font-weight:400;opacity:.7'>@{WebUtility.HtmlEncode(it.Username)}</span></div>");
            sb.Append(it.Html);
            sb.Append("</div></article>");
        }

        sb.Append($"<script nonce='{nonce}'>");
        sb.Append("function post(m){window.chrome.webview.postMessage(m)}");
        sb.Append("document.addEventListener('DOMContentLoaded',()=>requestAnimationFrame(()=>requestAnimationFrame(()=>post('rendered'))));");
        sb.Append($"window.chrome.webview.addEventListener('message',e=>{{if(e.data==='top'){{window.scrollTo(0,0)}}if(e.data==='bench'){{var f=new Array({ScrollSeconds}).fill(0),o=new Array({ScrollSeconds}).fill(0),t0=null;");
        sb.Append($"function step(ts){{if(t0===null)t0=ts;var t=(ts-t0)/1000;if(t>={ScrollSeconds}){{post('fps:'+f.join(',')+'|'+o.join(','));return}}f[Math.floor(t)]++;o[Math.floor(t)]=Math.round(window.scrollY);window.scrollTo(0,t*{ScrollPxPerSecond.ToString(CultureInfo.InvariantCulture)});requestAnimationFrame(step)}}requestAnimationFrame(step)}}}});");
        sb.Append("</script></body></html>");
        return sb.ToString();
    }

    // ---- shared ----

    private static double SinceStart() => (DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds;

    private void Record(string key, string unit, string value) => _results.Add($"{_renderer},{key},{unit},{value.Replace('\n', ' ')}");

    private void Record(string key, string unit, double value) => _results.Add(string.Create(CultureInfo.InvariantCulture, $"{_renderer},{key},{unit},{value:F0}"));

    private async Task Measure(string phase)
    {
        var script = FindScript();
        var psi = new ProcessStartInfo("powershell.exe", $"-NoProfile -NonInteractive -Command \"& '{script}' | ConvertTo-Json -Compress\"")
        {
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        using var p = Process.Start(psi)!;
        var output = (await p.StandardOutput.ReadToEndAsync()).Trim();
        await p.WaitForExitAsync();
        _results.Add($"{_renderer},memory.{phase},json,{output}");
    }

    private static string FindScript()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "scripts", "measure-memory.ps1");
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new FileNotFoundException("scripts/measure-memory.ps1 not found above " + AppContext.BaseDirectory);
    }

    private void Flush()
    {
        var stamp = DateTime.UtcNow.ToString("O");
        File.AppendAllLines(Path.Combine(SpikePaths.Root, "timings.csv"), _results.Select(r => stamp + "," + r));
    }
}
