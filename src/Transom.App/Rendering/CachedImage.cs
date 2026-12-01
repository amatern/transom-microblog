using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

using Transom.App.Services;

namespace Transom.App.Rendering;

/// <summary>
/// <c>rendering:CachedImage.Url="{x:Bind AvatarUrl}"</c> on an <see cref="Image"/> or
/// <see cref="PersonPicture"/> loads through <see cref="IImageCache"/>. Null, empty, whitespace or
/// non-http URLs mean "no image" (M1's crash shape): the Image stays empty over its placeholder,
/// and PersonPicture shows initials. Review Focus #7: on every change the old image is cleared
/// first, and a download that finishes after the container was recycled for another post is
/// dropped, so no post ever shows another post's picture.
/// </summary>
public static class CachedImage
{
    public static readonly DependencyProperty UrlProperty = DependencyProperty.RegisterAttached(
        "Url", typeof(string), typeof(CachedImage), new PropertyMetadata(null, OnUrlChanged));

    public static readonly DependencyProperty DecodePixelWidthProperty = DependencyProperty.RegisterAttached(
        "DecodePixelWidth", typeof(int), typeof(CachedImage), new PropertyMetadata(0));

    public static string? GetUrl(DependencyObject element) => (string?)element.GetValue(UrlProperty);

    public static void SetUrl(DependencyObject element, string? value) => element.SetValue(UrlProperty, value);

    public static int GetDecodePixelWidth(DependencyObject element) => (int)element.GetValue(DecodePixelWidthProperty);

    public static void SetDecodePixelWidth(DependencyObject element, int value) => element.SetValue(DecodePixelWidthProperty, value);

    private static async void OnUrlChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var url = e.NewValue as string;
        try
        {
            SetSource(d, null);
            if (!ImageUrlPolicy.IsHttpUrl(url))
            {
                return; // null, empty, relative, file:, UNC, data: ... all mean "no image".
            }

            var local = await App.Host.Services.GetRequiredService<IImageCache>().GetLocalUriAsync(url, CancellationToken.None);
            if (!string.Equals(GetUrl(d), url, StringComparison.Ordinal) || local is null)
            {
                return;
            }

            var bitmap = new BitmapImage { DecodePixelType = DecodePixelType.Logical };
            if (GetDecodePixelWidth(d) is > 0 and var width)
            {
                bitmap.DecodePixelWidth = width;
            }

            bitmap.UriSource = new Uri(local);
            SetSource(d, bitmap);
        }
        catch (Exception ex)
        {
            // Rule 12: this is an async void callback; nothing may escape it. A failed image is a
            // placeholder, not an error the user can act on, so log it.
            App.Host.Services.GetRequiredService<ILogger<Image>>().LogWarning(ex, "Showing image {Url} failed", url);
        }
    }

    private static void SetSource(DependencyObject d, ImageSource? source)
    {
        switch (d)
        {
            case Image image:
                image.Source = source;
                break;
            case PersonPicture picture:
                picture.ProfilePicture = source;
                break;
        }
    }
}