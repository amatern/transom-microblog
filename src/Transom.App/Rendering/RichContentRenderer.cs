using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;

using Transom.App.Services;
using Transom.Core.Rendering;

namespace Transom.App.Rendering;

/// <summary>Draws <see cref="RichContent"/> into a <see cref="RichTextBlock"/>. It sets no
/// colours: text, links, quotes and code inherit theme brushes, so a light/dark or high-contrast
/// switch while running re-colours everything (M-13). Quotes are indented and italic; list
/// items get "• " / "1. " markers.</summary>
internal static class RichContentRenderer
{
    private const double IndentPerLevel = 16;
    private static readonly FontFamily CodeFont = new("Cascadia Mono, Consolas");

    public static void Render(RichTextBlock target, RichContent content)
    {
        target.Blocks.Clear();
        foreach (var block in content.Blocks)
        {
            AddBlock(target, block, level: 0, quoted: false, marker: null);
        }
    }

    private static void AddBlock(RichTextBlock target, RichBlock block, int level, bool quoted, string? marker)
    {
        switch (block)
        {
            case RichParagraph paragraph:
                var p = NewParagraph(level, quoted);
                if (marker is not null)
                {
                    p.Inlines.Add(new Run { Text = marker });
                }

                AddInlines(p.Inlines, paragraph.Inlines);
                target.Blocks.Add(p);
                break;
            case RichQuote quote:
                foreach (var inner in quote.Blocks)
                {
                    AddBlock(target, inner, level + 1, quoted: true, marker: null);
                }
                break;
            case RichList list:
                for (var i = 0; i < list.Items.Count; i++)
                {
                    string? itemMarker = list.Ordered ? $"{i + 1}. " : "• ";
                    var item = list.Items[i];
                    if (item.Count == 0 || item[0] is not RichParagraph)
                    {
                        // The marker needs a paragraph to sit in; give it its own line.
                        var markerOnly = NewParagraph(level + 1, quoted);
                        markerOnly.Inlines.Add(new Run { Text = itemMarker });
                        target.Blocks.Add(markerOnly);
                        itemMarker = null;
                    }

                    for (var j = 0; j < item.Count; j++)
                    {
                        AddBlock(target, item[j], level + 1, quoted, j == 0 ? itemMarker : null);
                    }
                }
                break;
            case RichCodeBlock code:
                var c = NewParagraph(level, quoted);
                c.FontFamily = CodeFont;
                c.Inlines.Add(new Run { Text = code.Text });
                target.Blocks.Add(c);
                break;
        }
    }

    private static Paragraph NewParagraph(int level, bool quoted)
    {
        var paragraph = new Paragraph { Margin = new Thickness(level * IndentPerLevel, 0, 0, 8) };
        if (quoted)
        {
            paragraph.FontStyle = Windows.UI.Text.FontStyle.Italic;
        }

        return paragraph;
    }

    private static void AddInlines(InlineCollection target, IReadOnlyList<RichInline> inlines)
    {
        foreach (var inline in inlines)
        {
            switch (inline)
            {
                case RichText text:
                    target.Add(Styled(text));
                    break;
                case RichLineBreak:
                    target.Add(new LineBreak());
                    break;
                case RichLink link:
                    // NavigateUri: WinUI launches the default browser itself, and the link is
                    // keyboard- and Narrator-reachable. The parser guarantees absolute http(s) and
                    // no nested links. M4 swaps this for a routed Click to open @-mentions in-app.
                    if (!ImageUrlPolicy.IsHttpUrl(link.Href))
                    {
                        // Defence in depth: the parser already guarantees http(s); never launch anything else.
                        AddInlines(target, link.Inlines);
                        break;
                    }

                    var hyperlink = new Hyperlink { NavigateUri = new Uri(link.Href) };
                    AddInlines(hyperlink.Inlines, link.Inlines);
                    target.Add(hyperlink);
                    break;
            }
        }
    }

    private static Run Styled(RichText text)
    {
        var run = new Run { Text = text.Text };
        if (text.Style.HasFlag(RichStyle.Bold))
        {
            run.FontWeight = FontWeights.SemiBold;
        }
        if (text.Style.HasFlag(RichStyle.Italic))
        {
            run.FontStyle = Windows.UI.Text.FontStyle.Italic;
        }
        if (text.Style.HasFlag(RichStyle.Code))
        {
            run.FontFamily = CodeFont;
        }

        return run;
    }
}