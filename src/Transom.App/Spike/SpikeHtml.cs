using HtmlAgilityPack;

using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;

namespace Transom.App.Spike;

/// <summary>Spike only. A quick HtmlAgilityPack walk: p, br, a, strong/b, em/i, blockquote, ul/ol/li,
/// code, pre. img goes to thumbnails; iframe/video/audio/embed/table set Unsupported.</summary>
internal sealed class SpikeHtml
{
    private static readonly HashSet<string> BlockTags = ["p", "div", "blockquote", "ul", "ol", "li", "pre", "table", "iframe", "video", "audio", "figure"];

    public List<Paragraph> Paragraphs { get; } = [];

    public List<(string Src, string Alt)> Images { get; } = [];

    public bool Unsupported { get; private set; }

    public static SpikeHtml Convert(string html)
    {
        var doc = new HtmlDocument();
        doc.LoadHtml(html);
        var c = new SpikeHtml();
        c.Blocks(doc.DocumentNode, 0);
        return c;
    }

    private void Blocks(HtmlNode parent, int indent)
    {
        Paragraph? loose = null;
        foreach (var n in parent.ChildNodes)
        {
            if (n.NodeType == HtmlNodeType.Element && BlockTags.Contains(n.Name))
            {
                loose = null;
                Block(n, indent);
            }
            else if (n.NodeType == HtmlNodeType.Element && n.Name == "img")
            {
                Img(n);
            }
            else
            {
                if (n.NodeType == HtmlNodeType.Text && string.IsNullOrWhiteSpace(n.InnerText) && loose is null)
                {
                    continue;
                }

                loose ??= NewParagraph(indent);
                Inline(n, loose.Inlines);
            }
        }
    }

    private Paragraph NewParagraph(int indent)
    {
        var p = new Paragraph { Margin = new Microsoft.UI.Xaml.Thickness(indent * 16, 0, 0, 8) };
        Paragraphs.Add(p);
        return p;
    }

    private void Block(HtmlNode n, int indent)
    {
        switch (n.Name)
        {
            case "blockquote":
                var before = Paragraphs.Count;
                Blocks(n, indent + 1);
                for (var i = before; i < Paragraphs.Count; i++)
                {
                    Paragraphs[i].FontStyle = Windows.UI.Text.FontStyle.Italic;
                }

                break;
            case "ul":
            case "ol":
                var k = 1;
                foreach (var li in n.ChildNodes.Where(c => c.Name == "li"))
                {
                    var p = NewParagraph(indent + 1);
                    p.Inlines.Add(new Run { Text = n.Name == "ol" ? $"{k++}. " : "• " });
                    foreach (var c in li.ChildNodes)
                    {
                        if (c.Name is "ul" or "ol")
                        {
                            Block(c, indent + 1);
                        }
                        else
                        {
                            Inline(c, p.Inlines);
                        }
                    }
                }

                break;
            case "pre":
                var pp = NewParagraph(indent);
                pp.FontFamily = new FontFamily("Consolas");
                pp.Inlines.Add(new Run { Text = HtmlEntity.DeEntitize(n.InnerText).TrimEnd() });
                break;
            case "iframe" or "video" or "audio" or "table":
                Unsupported = true;
                break;
            default:
                var para = NewParagraph(indent);
                foreach (var c in n.ChildNodes)
                {
                    Inline(c, para.Inlines);
                }

                if (para.Inlines.Count == 0)
                {
                    Paragraphs.Remove(para);
                }

                break;
        }
    }

    private void Img(HtmlNode n)
    {
        var src = n.GetAttributeValue("src", "");
        if (Uri.TryCreate(src, UriKind.Absolute, out var u) && (u.Scheme == "http" || u.Scheme == "https"))
        {
            Images.Add((src, HtmlEntity.DeEntitize(n.GetAttributeValue("alt", ""))));
        }
    }

    private void Inline(HtmlNode n, InlineCollection into)
    {
        if (n.NodeType == HtmlNodeType.Text)
        {
            var t = HtmlEntity.DeEntitize(n.InnerText);
            if (t.Length > 0)
            {
                into.Add(new Run { Text = t });
            }

            return;
        }

        if (n.NodeType != HtmlNodeType.Element)
        {
            return;
        }

        switch (n.Name)
        {
            case "br":
                into.Add(new LineBreak());
                break;
            case "img":
                Img(n);
                break;
            case "a":
                var link = new Hyperlink();
                if (Uri.TryCreate(n.GetAttributeValue("href", ""), UriKind.Absolute, out var u) && (u.Scheme == "http" || u.Scheme == "https"))
                {
                    link.NavigateUri = u;
                }

                Children(n, link.Inlines);
                into.Add(link);
                break;
            case "strong" or "b":
                var b = new Bold();
                Children(n, b.Inlines);
                into.Add(b);
                break;
            case "em" or "i":
                var it = new Italic();
                Children(n, it.Inlines);
                into.Add(it);
                break;
            case "code":
                var code = new Span { FontFamily = new FontFamily("Consolas") };
                Children(n, code.Inlines);
                into.Add(code);
                break;
            case "iframe" or "video" or "audio" or "embed" or "table":
                Unsupported = true;
                break;
            default:
                Children(n, into);
                break;
        }
    }

    private void Children(HtmlNode n, InlineCollection into)
    {
        foreach (var c in n.ChildNodes)
        {
            Inline(c, into);
        }
    }
}
