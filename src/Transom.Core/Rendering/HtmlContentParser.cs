using System.Text.RegularExpressions;

using HtmlAgilityPack;

namespace Transom.Core.Rendering;

/// <summary>Parses a post's <c>content_html</c> into <see cref="RichContent"/>. See the task notes
/// in the M3 plan and SPEC.md §6.3 for the tag rules. Never throws on bad HTML.</summary>
public static partial class HtmlContentParser
{
    private const int MaxDepth = 32;

    // HtmlAgilityPack's parser is super-linear in nesting depth (about 8 s at 20,000 levels) and its
    // own tree walks are recursive (they overflow the stack from about 10,000 levels), so a hostile
    // document must be stopped while parsing. Real posts nest a handful of levels.
    private const int MaxParseNesting = 256;

    private static readonly HashSet<string> Dropped = new(StringComparer.OrdinalIgnoreCase)
        { "script", "style", "template", "noscript", "head", "title", "meta", "link" };

    private static readonly HashSet<string> Unsupported = new(StringComparer.OrdinalIgnoreCase)
        { "iframe", "video", "audio", "object", "embed", "canvas", "svg", "math", "form", "input", "button", "select", "textarea" };

    private static readonly HashSet<string> Blocks = new(StringComparer.OrdinalIgnoreCase)
    {
        "p", "div", "blockquote", "ul", "ol", "li", "pre", "h1", "h2", "h3", "h4", "h5", "h6", "hr",
        "table", "thead", "tbody", "tfoot", "tr", "figure", "figcaption", "section", "article",
        "header", "footer", "aside", "details", "summary", "dl", "dt", "dd", "address", "main", "nav",
    };

    /// <summary>Parses <paramref name="html"/>; relative links and images resolve against
    /// <paramref name="baseUri"/> (the post's URL) or are dropped if there is none. Only absolute
    /// http(s) links and images are ever emitted.</summary>
    /// <param name="html">The <c>content_html</c>, or null.</param>
    /// <param name="baseUri">The post's URL, for resolving relative references.</param>
    public static RichContent Parse(string? html, Uri? baseUri = null)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return RichContent.Empty;
        }

        var document = new HtmlDocument { OptionMaxNestedChildNodes = MaxParseNesting };
        try
        {
            document.LoadHtml(html);
        }
        catch (Exception)
        {
            // Too deeply nested (or otherwise unparseable): show the bare text and offer Open in browser.
            return PlainTextFallback(html);
        }

        var context = new Context(baseUri);
        var blocks = context.ParseBlocks(document.DocumentNode.ChildNodes, depth: 0);
        return new RichContent(blocks, context.Images, context.HasUnsupportedContent);
    }

    private static RichContent PlainTextFallback(string html)
    {
        var text = Collapse(HtmlEntity.DeEntitize(StripTags(html))).Trim();
        return text.Length == 0
            ? new RichContent([], [], true)
            : new RichContent([new RichParagraph([new RichText(text, RichStyle.None)])], [], true);
    }

    // Linear and non-recursive: drops everything between '<' and the next '>'.
    private static string StripTags(string html)
    {
        var builder = new System.Text.StringBuilder(html.Length);
        var inTag = false;
        foreach (var c in html)
        {
            if (inTag)
            {
                inTag = c != '>';
            }
            else if (c == '<')
            {
                inTag = true;
                builder.Append(' ');
            }
            else
            {
                builder.Append(c);
            }
        }

        return builder.ToString();
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    // Iterative stand-in for HtmlNode.InnerText, which recurses once per nesting level. Skips
    // comments and script/style-like content.
    private static string Text(HtmlNode root)
    {
        var builder = new System.Text.StringBuilder();
        var stack = new Stack<HtmlNode>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            if (node.NodeType == HtmlNodeType.Text)
            {
                builder.Append(((HtmlTextNode)node).Text);
            }
            else if (node.NodeType is HtmlNodeType.Element or HtmlNodeType.Document && !Dropped.Contains(node.Name))
            {
                for (var child = node.LastChild; child is not null; child = child.PreviousSibling)
                {
                    stack.Push(child);
                }
            }
        }

        return HtmlEntity.DeEntitize(builder.ToString()) ?? string.Empty;
    }

    private static string Collapse(string text) => Whitespace().Replace(text, " ");

    private sealed class Context(Uri? baseUri)
    {
        private readonly HashSet<string> _imageUrls = new(StringComparer.Ordinal);

        public List<RichImage> Images { get; } = [];

        public bool HasUnsupportedContent { get; private set; }

        public List<RichBlock> ParseBlocks(IEnumerable<HtmlNode> nodes, int depth)
        {
            var blocks = new List<RichBlock>();
            var inlines = new List<RichInline>();
            foreach (var node in nodes)
            {
                if (node.NodeType == HtmlNodeType.Element && Blocks.Contains(node.Name))
                {
                    Flush(blocks, inlines);
                    blocks.AddRange(ParseBlockElement(node, depth + 1));
                }
                else
                {
                    inlines.AddRange(ParseInline(node, RichStyle.None, depth + 1, insideLink: false));
                }
            }

            Flush(blocks, inlines);
            return blocks;
        }

        private IEnumerable<RichBlock> ParseBlockElement(HtmlNode node, int depth)
        {
            if (depth > MaxDepth)
            {
                return Flattened(node);
            }

            switch (node.Name)
            {
                case "blockquote":
                    var quoted = ParseBlocks(node.ChildNodes, depth);
                    return quoted.Count == 0 ? [] : [new RichQuote(quoted)];
                case "ul":
                case "ol":
                    var items = node.ChildNodes
                        .Where(child => child.Name == "li")
                        .Select(li => (IReadOnlyList<RichBlock>)ParseBlocks(li.ChildNodes, depth + 1))
                        .ToList();
                    return items.Count == 0 ? [] : [new RichList(node.Name == "ol", items)];
                case "pre":
                    var code = Text(node).Replace("\r\n", "\n").TrimEnd('\n', ' ');
                    return code.Length == 0 ? [] : [new RichCodeBlock(code)];
                case "h1" or "h2" or "h3" or "h4" or "h5" or "h6":
                    var heading = Trim(node.ChildNodes.SelectMany(child => ParseInline(child, RichStyle.Bold, depth + 1, insideLink: false)).ToList());
                    return heading.Count == 0 ? [] : [new RichParagraph(heading)];
                case "hr":
                    return [];
                case "table":
                    HasUnsupportedContent = true;
                    return ParseBlocks(node.ChildNodes, depth);
                default:
                    return ParseBlocks(node.ChildNodes, depth);
            }
        }

        private IEnumerable<RichInline> ParseInline(HtmlNode node, RichStyle style, int depth, bool insideLink)
        {
            if (node.NodeType == HtmlNodeType.Text)
            {
                var text = Collapse(Text(node));
                return text.Length == 0 ? [] : [new RichText(text, style)];
            }
            if (node.NodeType != HtmlNodeType.Element)
            {
                return [];
            }
            if (Dropped.Contains(node.Name))
            {
                return [];
            }
            if (Unsupported.Contains(node.Name))
            {
                HasUnsupportedContent = true;
                return [];
            }
            if (depth > MaxDepth)
            {
                HasUnsupportedContent = true;
                var flat = Collapse(Text(node));
                return flat.Length == 0 ? [] : [new RichText(flat, style)];
            }

            switch (node.Name)
            {
                case "br":
                    return [new RichLineBreak()];
                case "img":
                    AddImage(node);
                    return [];
                case "strong" or "b":
                    return Children(node, style | RichStyle.Bold, depth, insideLink);
                case "em" or "i":
                    return Children(node, style | RichStyle.Italic, depth, insideLink);
                case "code":
                    return Children(node, style | RichStyle.Code, depth, insideLink);
                case "table" or "thead" or "tbody" or "tfoot" or "tr" or "td" or "th":
                    // A table inside inline context (e.g. <center><table>): keep its text, flag it.
                    HasUnsupportedContent = true;
                    return [.. Children(node, style, depth, insideLink), new RichText(" ", style)];
                case "a":
                    var href = insideLink ? null : Resolve(HtmlEntity.DeEntitize(node.GetAttributeValue("href", string.Empty)));
                    var children = Children(node, style, depth, insideLink: insideLink || href is not null);
                    return href is null || children.Count == 0 ? children : [new RichLink(href.AbsoluteUri, children)];
                default:
                    return Children(node, style, depth, insideLink);
            }
        }

        private List<RichInline> Children(HtmlNode node, RichStyle style, int depth, bool insideLink)
            => node.ChildNodes.SelectMany(child => ParseInline(child, style, depth + 1, insideLink)).ToList();

        private IEnumerable<RichBlock> Flattened(HtmlNode node)
        {
            HasUnsupportedContent = true;
            var text = Collapse(Text(node)).Trim();
            return text.Length == 0 ? [] : [new RichParagraph([new RichText(text, RichStyle.None)])];
        }

        private void AddImage(HtmlNode node)
        {
            if (Resolve(HtmlEntity.DeEntitize(node.GetAttributeValue("src", string.Empty))) is { } uri && _imageUrls.Add(uri.AbsoluteUri))
            {
                var alt = HtmlEntity.DeEntitize(node.GetAttributeValue("alt", string.Empty))?.Trim();
                Images.Add(new RichImage(uri.AbsoluteUri, string.IsNullOrEmpty(alt) ? null : alt));
            }
        }

        // Only absolute http(s) survives. On Linux, Uri.TryCreate("/x", Absolute) yields file:///x,
        // hence the scheme check before falling back to resolving against the post.
        private Uri? Resolve(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }

            value = value.Trim();
            if (Uri.TryCreate(value, UriKind.Absolute, out var absolute) && IsHttp(absolute))
            {
                return absolute;
            }

            return baseUri is not null && Uri.TryCreate(baseUri, value, out var relative) && IsHttp(relative) ? relative : null;
        }

        private static bool IsHttp(Uri uri) => uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps;

        private static void Flush(List<RichBlock> blocks, List<RichInline> inlines)
        {
            var trimmed = Trim(inlines);
            if (trimmed.Count > 0)
            {
                blocks.Add(new RichParagraph(trimmed));
            }

            inlines.Clear();
        }

        // Trims whitespace at the paragraph's edges and after each line break, and drops runs that
        // end up empty.
        private static List<RichInline> Trim(List<RichInline> inlines)
        {
            var result = new List<RichInline>();
            var atLineStart = true;
            foreach (var inline in inlines)
            {
                if (inline is RichText text)
                {
                    var value = atLineStart ? text.Text.TrimStart() : text.Text;
                    if (value.Length == 0)
                    {
                        continue;
                    }

                    result.Add(text with { Text = value });
                    atLineStart = false;
                }
                else
                {
                    if (inline is RichLineBreak && result.Count > 0 && result[^1] is RichText before)
                    {
                        result[^1] = before with { Text = before.Text.TrimEnd() };
                    }

                    result.Add(inline);
                    atLineStart = inline is RichLineBreak;
                }
            }

            while (result.Count > 0 && result[^1] is RichLineBreak)
            {
                result.RemoveAt(result.Count - 1);
            }
            if (result.Count > 0 && result[^1] is RichText last)
            {
                var value = last.Text.TrimEnd();
                if (value.Length == 0)
                {
                    result.RemoveAt(result.Count - 1);
                }
                else
                {
                    result[^1] = last with { Text = value };
                }
            }

            return result;
        }
    }
}