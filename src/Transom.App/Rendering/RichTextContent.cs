using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;

using Transom.Core.Rendering;

namespace Transom.App.Rendering;

/// <summary><c>rendering:RichTextContent.Content="{x:Bind Content}"</c> on a RichTextBlock renders
/// it. ListView recycles containers, so every change re-renders from scratch.</summary>
public static class RichTextContent
{
    public static readonly DependencyProperty ContentProperty = DependencyProperty.RegisterAttached(
        "Content", typeof(RichContent), typeof(RichTextContent), new PropertyMetadata(null, OnContentChanged));

    public static RichContent? GetContent(DependencyObject element) => (RichContent?)element.GetValue(ContentProperty);

    public static void SetContent(DependencyObject element, RichContent? value) => element.SetValue(ContentProperty, value);

    private static void OnContentChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not RichTextBlock block)
        {
            return;
        }

        try
        {
            RichContentRenderer.Render(block, e.NewValue as RichContent ?? RichContent.Empty);
        }
        catch (Exception ex)
        {
            // A post that can't be drawn must not take the list down with it (Review Focus #4).
            App.Host.Services.GetRequiredService<ILogger<RichTextBlock>>().LogError(ex, "Rendering a post failed");
            block.Blocks.Clear();
            var paragraph = new Paragraph();
            paragraph.Inlines.Add(new Run { Text = "This post couldn't be displayed. Use Open in browser." });
            block.Blocks.Add(paragraph);
        }
    }
}