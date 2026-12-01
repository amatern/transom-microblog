using System.Text;

namespace Transom.Core.Rendering;

/// <summary>Inline text styles; combinable.</summary>
[Flags]
public enum RichStyle
{
    /// <summary>Plain.</summary>
    None = 0,
    /// <summary>strong/b.</summary>
    Bold = 1,
    /// <summary>em/i.</summary>
    Italic = 2,
    /// <summary>Inline code.</summary>
    Code = 4,
}

/// <summary>A block of post content.</summary>
public abstract record RichBlock;

/// <summary>A paragraph of inlines.</summary>
/// <param name="Inlines">The paragraph's inline content.</param>
public sealed record RichParagraph(IReadOnlyList<RichInline> Inlines) : RichBlock;

/// <summary>A blockquote.</summary>
/// <param name="Blocks">The quoted blocks.</param>
public sealed record RichQuote(IReadOnlyList<RichBlock> Blocks) : RichBlock;

/// <summary>A list; each item is its own sequence of blocks.</summary>
/// <param name="Ordered">True for an ordered list.</param>
/// <param name="Items">The list items.</param>
public sealed record RichList(bool Ordered, IReadOnlyList<IReadOnlyList<RichBlock>> Items) : RichBlock;

/// <summary>Preformatted code, whitespace preserved.</summary>
/// <param name="Text">The code text.</param>
public sealed record RichCodeBlock(string Text) : RichBlock;

/// <summary>An inline element.</summary>
public abstract record RichInline;

/// <summary>A run of text in one style.</summary>
/// <param name="Text">The text.</param>
/// <param name="Style">The combined style.</param>
public sealed record RichText(string Text, RichStyle Style) : RichInline;

/// <summary>A link. <see cref="Href"/> is always an absolute http(s) URI, and
/// <see cref="Inlines"/> never contains another link.</summary>
/// <param name="Href">The absolute http(s) target.</param>
/// <param name="Inlines">The link's content.</param>
public sealed record RichLink(string Href, IReadOnlyList<RichInline> Inlines) : RichInline;

/// <summary>A line break.</summary>
public sealed record RichLineBreak : RichInline;

/// <summary>An image taken out of the text flow, shown as a thumbnail below it.</summary>
/// <param name="Url">The absolute http(s) image URL.</param>
/// <param name="AltText">The alt text, if any.</param>
public sealed record RichImage(string Url, string? AltText);

/// <summary>A post body parsed for native rendering (SPEC.md §6.3).
/// <see cref="HasUnsupportedContent"/> means something couldn't be shown (video, iframe, table,
/// extreme nesting), so the UI offers Open in browser.</summary>
/// <param name="Blocks">The body blocks.</param>
/// <param name="Images">Images taken out of the flow.</param>
/// <param name="HasUnsupportedContent">True if something couldn't be rendered.</param>
public sealed record RichContent(IReadOnlyList<RichBlock> Blocks, IReadOnlyList<RichImage> Images, bool HasUnsupportedContent)
{
    /// <summary>No content.</summary>
    public static RichContent Empty { get; } = new([], [], false);

    /// <summary>The text for accessible names and previews, whitespace-collapsed, truncated with "…"
    /// past <paramref name="maxLength"/>.</summary>
    /// <param name="maxLength">The maximum length, including the ellipsis.</param>
    public string ToPlainText(int maxLength = int.MaxValue)
    {
        var builder = new StringBuilder();
        AppendBlocks(builder, Blocks);
        var text = builder.ToString().Trim();
        return text.Length <= maxLength ? text : string.Concat(text.AsSpan(0, maxLength - 1).TrimEnd(), "…");
    }

    private static void AppendBlocks(StringBuilder builder, IEnumerable<RichBlock> blocks)
    {
        foreach (var block in blocks)
        {
            switch (block)
            {
                case RichParagraph paragraph:
                    AppendInlines(builder, paragraph.Inlines);
                    break;
                case RichQuote quote:
                    AppendBlocks(builder, quote.Blocks);
                    break;
                case RichList list:
                    foreach (var item in list.Items)
                    {
                        AppendBlocks(builder, item);
                    }
                    break;
                case RichCodeBlock code:
                    builder.Append(code.Text);
                    break;
            }

            if (builder.Length > 0 && builder[^1] != ' ')
            {
                builder.Append(' ');
            }
        }
    }

    private static void AppendInlines(StringBuilder builder, IEnumerable<RichInline> inlines)
    {
        foreach (var inline in inlines)
        {
            switch (inline)
            {
                case RichText text:
                    builder.Append(text.Text);
                    break;
                case RichLink link:
                    AppendInlines(builder, link.Inlines);
                    break;
                case RichLineBreak:
                    builder.Append(' ');
                    break;
            }
        }
    }
}