using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Transom.App.Spike;

public sealed partial class SpikeItemControl : UserControl
{
    public SpikeItemControl() => InitializeComponent();

    internal void Bind(SpikeItem item)
    {
        var display = !string.IsNullOrWhiteSpace(item.Name) ? item.Name : !string.IsNullOrWhiteSpace(item.Username) ? "@" + item.Username : "Unknown";
        Header.Text = display + (string.IsNullOrWhiteSpace(item.Username) ? "" : "  @" + item.Username);
        Avatar.DisplayName = display;
        Avatar.ProfilePicture = null; // clear immediately: a recycled container must not show the old person
        if (Uri.TryCreate(item.Avatar, UriKind.Absolute, out var av) && (av.Scheme == Uri.UriSchemeHttp || av.Scheme == Uri.UriSchemeHttps))
        {
            Avatar.ProfilePicture = new BitmapImage { UriSource = av, DecodePixelWidth = 80 };
        }

        var c = SpikeHtml.Convert(item.Html);
        Body.Blocks.Clear();
        foreach (var p in c.Paragraphs)
        {
            Body.Blocks.Add(p);
        }

        Note.Visibility = c.Unsupported ? Visibility.Visible : Visibility.Collapsed;
        Thumbs.Children.Clear();
        foreach (var (src, alt) in c.Images)
        {
            var img = new Image { Height = 160, MaxWidth = 240, Stretch = Stretch.UniformToFill };
            AutomationProperties.SetName(img, string.IsNullOrWhiteSpace(alt) ? "Image" : alt);
            var bmp = new BitmapImage { DecodePixelWidth = 240 };
            bmp.ImageFailed += (_, _) => img.Source = null;
            bmp.UriSource = new Uri(src);
            img.Source = bmp;
            Thumbs.Children.Add(img);
        }
    }
}
