using Transom.Core.Rendering;

namespace Transom.App.ViewModels;

/// <summary>One photo on a timeline post. <see cref="Siblings"/> is the post's full photo list, so
/// the viewer can step between them.</summary>
public sealed class TimelineImageViewModel
{
    private TimelineImageViewModel(string url, string? altText, int position, IReadOnlyList<TimelineImageViewModel> siblings)
    {
        Url = url;
        AltText = altText;
        Position = position;
        Siblings = siblings;
    }

    public string Url { get; }
    public string? AltText { get; }
    public int Position { get; }
    public IReadOnlyList<TimelineImageViewModel> Siblings { get; }
    public int Total => Siblings.Count;
    public string AltTextOrPlaceholder => string.IsNullOrWhiteSpace(AltText) ? "No description" : AltText;
    public string AutomationName => $"Image {Position} of {Total}: {AltTextOrPlaceholder}. Open full size";

    public static IReadOnlyList<TimelineImageViewModel> For(IReadOnlyList<RichImage> images)
    {
        var list = new List<TimelineImageViewModel>(images.Count);
        for (var i = 0; i < images.Count; i++)
        {
            list.Add(new TimelineImageViewModel(images[i].Url, images[i].AltText, i + 1, list));
        }

        return list;
    }
}