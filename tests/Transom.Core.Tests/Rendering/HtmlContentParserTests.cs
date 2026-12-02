using Transom.Core.Rendering;

namespace Transom.Core.Tests.Rendering;

public class HtmlContentParserTests
{
    private static readonly Uri PostUrl = new("https://alice.example.blog/2026/09/27/post.html");

    private static RichParagraph SingleParagraph(RichContent content)
        => Assert.IsType<RichParagraph>(Assert.Single(content.Blocks));

    [Fact]
    public void Paragraphs_AndStyles()
    {
        var content = HtmlContentParser.Parse("<p>Hello <strong>bold <em>both</em></strong> and <code>x()</code></p><p>Two</p>");

        Assert.Equal(2, content.Blocks.Count);
        var first = Assert.IsType<RichParagraph>(content.Blocks[0]);
        Assert.Collection(first.Inlines,
            i => Assert.Equal(new RichText("Hello ", RichStyle.None), i),
            i => Assert.Equal(new RichText("bold ", RichStyle.Bold), i),
            i => Assert.Equal(new RichText("both", RichStyle.Bold | RichStyle.Italic), i),
            i => Assert.Equal(new RichText(" and ", RichStyle.None), i),
            i => Assert.Equal(new RichText("x()", RichStyle.Code), i));
        Assert.False(content.HasUnsupportedContent);
    }

    [Fact]
    public void BareText_WithoutParagraphTags_BecomesOneParagraph_WhitespaceCollapsed()
    {
        var paragraph = SingleParagraph(HtmlContentParser.Parse("  Just   text,\n  no tags.  "));

        Assert.Equal(new RichText("Just text, no tags.", RichStyle.None), Assert.Single(paragraph.Inlines));
    }

    [Fact]
    public void LineBreaks_AreKept_AndTheNextLineIsNotIndented()
    {
        var paragraph = SingleParagraph(HtmlContentParser.Parse("<p>one<br>\n  two</p>"));

        Assert.Collection(paragraph.Inlines,
            i => Assert.Equal(new RichText("one", RichStyle.None), i),
            i => Assert.IsType<RichLineBreak>(i),
            i => Assert.Equal(new RichText("two", RichStyle.None), i));
    }

    [Fact]
    public void Entities_AndEmoji_Survive()
    {
        var paragraph = SingleParagraph(HtmlContentParser.Parse("<p>Fish &amp; chips &#8212; 👩🏽‍💻 🇳🇿</p>"));

        Assert.Equal("Fish & chips — 👩🏽‍💻 🇳🇿", Assert.IsType<RichText>(Assert.Single(paragraph.Inlines)).Text);
    }

    [Fact]
    public void Links_AndMentions_BecomeLinks()
    {
        var paragraph = SingleParagraph(HtmlContentParser.Parse(
            """<p>Hi <a href="https://micro.blog/bob">@bob</a>, see <a href="https://example.com/a?b=1&amp;c=2">this</a></p>"""));

        var mention = Assert.IsType<RichLink>(paragraph.Inlines[1]);
        Assert.Equal("https://micro.blog/bob", mention.Href);
        Assert.Equal(new RichText("@bob", RichStyle.None), Assert.Single(mention.Inlines));
        Assert.Equal("https://example.com/a?b=1&c=2", Assert.IsType<RichLink>(paragraph.Inlines[3]).Href);
    }

    [Fact]
    public void RelativeLink_ResolvesAgainstThePost()
    {
        var paragraph = SingleParagraph(HtmlContentParser.Parse("""<p><a href="/about/">About</a></p>""", PostUrl));

        Assert.Equal("https://alice.example.blog/about/", Assert.IsType<RichLink>(Assert.Single(paragraph.Inlines)).Href);
    }

    // On Linux, Uri.TryCreate("/about/", Absolute) succeeds as file:///about/. Without the scheme
    // check this would become a file: link.
    [Theory]
    [InlineData("/about/")]
    [InlineData("about.html")]
    [InlineData("javascript:alert(1)")]
    [InlineData("JaVaScRiPt:alert(1)")]
    [InlineData("data:text/html,<script>alert(1)</script>")]
    [InlineData("file:///C:/Windows")]
    [InlineData("\\\\server\\share\\x")]
    [InlineData("//server/share/x")]
    [InlineData("mailto:a@example.com")]
    [InlineData("ftp://example.com/x")]
    [InlineData("")]
    public void NonHttpLink_WithoutBase_DegradesToText(string href)
    {
        var paragraph = SingleParagraph(HtmlContentParser.Parse($"""<p><a href="{href.Replace("\"", "&quot;")}">About</a></p>"""));

        Assert.Equal(new RichText("About", RichStyle.None), Assert.Single(paragraph.Inlines));
    }

    // With a base URL, relative hrefs resolve, but non-http(s) absolute ones must still be dropped.
    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("JAVASCRIPT:alert(1)")]
    [InlineData("data:text/html,<script>alert(1)</script>")]
    [InlineData("file:///C:/Windows")]
    [InlineData("\\\\server\\share\\x")]
    [InlineData("mailto:a@example.com")]
    [InlineData("ftp://example.com/x")]
    public void NonHttpLink_WithBase_DegradesToText(string href)
    {
        var paragraph = SingleParagraph(HtmlContentParser.Parse($"""<p><a href="{href.Replace("\"", "&quot;")}">About</a></p>""", PostUrl));

        Assert.Equal(new RichText("About", RichStyle.None), Assert.Single(paragraph.Inlines));
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:image/png;base64,AAAA")]
    [InlineData("file:///C:/Windows/x.png")]
    [InlineData("\\\\server\\share\\x.png")]
    [InlineData("//server/share/x.png")]
    [InlineData("/uploads/x.png")]
    [InlineData("x.png")]
    [InlineData("ftp://example.com/x.png")]
    [InlineData("")]
    public void NonHttpImage_WithoutBase_IsDropped(string src)
    {
        var content = HtmlContentParser.Parse($"""<p>pic</p><img src="{src.Replace("\"", "&quot;")}">""");

        Assert.Empty(content.Images);
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:image/png;base64,AAAA")]
    [InlineData("file:///C:/Windows/x.png")]
    [InlineData("\\\\server\\share\\x.png")]
    [InlineData("ftp://example.com/x.png")]
    public void NonHttpImage_WithBase_IsDropped(string src)
    {
        var content = HtmlContentParser.Parse($"""<p>pic</p><img src="{src.Replace("\"", "&quot;")}">""", PostUrl);

        Assert.Empty(content.Images);
    }

    [Fact]
    public void EveryEmittedUri_IsAbsoluteHttpOrHttps()
    {
        const string html = """
            <p><a href="javascript:x">a</a><a href="data:text/html,x">b</a><a href="file:///x">c</a>
            <a href="\\srv\sh">d</a><a href="/rel">e</a><a href="https://ok.example/">f</a>
            <img src="data:image/png;base64,AAAA"><img src="file:///x.png"><img src="/p.png"><img src="https://ok.example/i.png"></p>
            """;

        foreach (var baseUri in new Uri?[] { null, PostUrl })
        {
            var content = HtmlContentParser.Parse(html, baseUri);

            foreach (var image in content.Images)
            {
                AssertHttp(image.Url);
            }
            foreach (var link in content.Blocks.OfType<RichParagraph>().SelectMany(p => p.Inlines).OfType<RichLink>())
            {
                AssertHttp(link.Href);
            }
        }

        static void AssertHttp(string url)
        {
            Assert.True(Uri.TryCreate(url, UriKind.Absolute, out var uri));
            Assert.Contains(uri.Scheme, new[] { "http", "https" });
        }
    }

    [Fact]
    public void NestedLinks_AreFlattened()
    {
        var paragraph = SingleParagraph(HtmlContentParser.Parse(
            """<p><a href="https://a.example/">outer <a href="https://b.example/">inner</a></a></p>"""));

        foreach (var link in paragraph.Inlines.OfType<RichLink>())
        {
            Assert.DoesNotContain(link.Inlines, i => i is RichLink);
        }
    }

    [Fact]
    public void Images_LeaveTheFlow_WithAltText_AndLinkedImagesLeaveNoEmptyLink()
    {
        var content = HtmlContentParser.Parse(
            """<p>Look:</p><a href="https://alice.example.blog/photo.jpg"><img src="https://alice.example.blog/photo.jpg" alt="A heron"></a><img src="/uploads/b.png">""",
            PostUrl);

        Assert.Equal(
            new[] { new RichImage("https://alice.example.blog/photo.jpg", "A heron"), new RichImage("https://alice.example.blog/uploads/b.png", null) },
            content.Images);
        Assert.Equal(new RichText("Look:", RichStyle.None), Assert.Single(SingleParagraph(content).Inlines));
    }

    [Fact]
    public void Blockquote_AndLists()
    {
        var content = HtmlContentParser.Parse("<blockquote><p>Quoted</p></blockquote><ul><li>One</li><li><p>Two</p><ol><li>Nested</li></ol></li></ul>");

        var quote = Assert.IsType<RichQuote>(content.Blocks[0]);
        Assert.IsType<RichParagraph>(Assert.Single(quote.Blocks));
        var list = Assert.IsType<RichList>(content.Blocks[1]);
        Assert.False(list.Ordered);
        Assert.Equal(2, list.Items.Count);
        var nested = Assert.IsType<RichList>(list.Items[1][1]);
        Assert.True(nested.Ordered);
    }

    [Fact]
    public void Pre_KeepsWhitespace()
    {
        var content = HtmlContentParser.Parse("<pre><code>if (x)\n    y();\n</code></pre>");

        Assert.Equal("if (x)\n    y();", Assert.IsType<RichCodeBlock>(Assert.Single(content.Blocks)).Text);
    }

    [Fact]
    public void UnknownTags_DegradeToText()
    {
        var paragraph = SingleParagraph(HtmlContentParser.Parse("<p><span class=\"x\">a</span><mark>b</mark><sup>c</sup></p>"));

        Assert.Equal("abc", string.Concat(paragraph.Inlines.OfType<RichText>().Select(t => t.Text)));
    }

    [Fact]
    public void ScriptsAndStyles_AreDroppedSilently()
    {
        var content = HtmlContentParser.Parse("<p>ok</p><script>alert(1)</script><style>p{}</style>");

        Assert.Equal("ok", content.ToPlainText());
        Assert.False(content.HasUnsupportedContent);
    }

    // Review Focus #4.
    [Theory]
    [InlineData("<p>Watch</p><iframe src=\"https://video.example/1\"></iframe>")]
    [InlineData("<p>Watch</p><video src=\"https://video.example/1.mp4\">fallback</video>")]
    [InlineData("<p>Listen</p><audio src=\"https://audio.example/1.mp3\"></audio>")]
    [InlineData("<p>Embed</p><embed src=\"https://x.example/\">")]
    public void UnsupportedMedia_IsFlagged_TextKept(string html)
    {
        var content = HtmlContentParser.Parse(html);

        Assert.True(content.HasUnsupportedContent);
        Assert.DoesNotContain("fallback", content.ToPlainText());
        Assert.Equal(html.Substring(3, html.IndexOf("</p>", StringComparison.Ordinal) - 3), content.ToPlainText());
        Assert.Single(content.Blocks);
    }

    [Fact]
    public void Table_IsFlagged_AndDegradesToItsText()
    {
        var content = HtmlContentParser.Parse("<table><tr><td>a</td><td>b</td></tr></table>");

        Assert.True(content.HasUnsupportedContent);
        Assert.Contains("a", content.ToPlainText());
        Assert.Contains("b", content.ToPlainText());
    }

    [Fact]
    public void MalformedHtml_DoesNotThrow()
    {
        var content = HtmlContentParser.Parse("<p>open <b>bold <i>both</p><li>stray</ul></blockquote>");

        Assert.Contains("stray", content.ToPlainText());
    }

    [Fact]
    public void DeepNesting_IsFlattened_NotAStackOverflow()
    {
        var html = string.Concat(Enumerable.Repeat("<blockquote><span>", 500)) + "deep" + string.Concat(Enumerable.Repeat("</span></blockquote>", 500));

        var content = HtmlContentParser.Parse(html);

        Assert.True(content.HasUnsupportedContent);
        Assert.Contains("deep", content.ToPlainText());
    }

    [Fact]
    public void DeepNesting_200Levels_DoesNotThrow()
    {
        var html = string.Concat(Enumerable.Repeat("<div><b><a href=\"https://x.example/\">", 200)) + "deep"
            + string.Concat(Enumerable.Repeat("</a></b></div>", 200));

        var content = HtmlContentParser.Parse(html);

        Assert.True(content.HasUnsupportedContent);
        Assert.Contains("deep", content.ToPlainText());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("<p> </p>")]
    public void EmptyInput_IsEmptyContent(string? html)
    {
        var content = HtmlContentParser.Parse(html);

        Assert.Empty(content.Blocks);
        Assert.Empty(content.Images);
        Assert.Equal(string.Empty, content.ToPlainText());
    }

    [Fact]
    public void ToPlainText_JoinsBlocks_AndTruncatesWithAnEllipsis()
    {
        var content = HtmlContentParser.Parse("<p>First paragraph.</p><ul><li>item</li></ul>");

        Assert.Equal("First paragraph. item", content.ToPlainText());
        Assert.Equal("First…", content.ToPlainText(maxLength: 6));
    }

    [Theory]
    [InlineData("<span>", "</span>")]
    [InlineData("<div>", "</div>")]
    [InlineData("<blockquote>", "</blockquote>")]
    [InlineData("<ul><li>", "</li></ul>")]
    [InlineData("<b><a href=\"https://x.example/\">", "</a></b>")]
    public void HostileNesting_100000Deep_DoesNotCrash_AndTextSurvives(string open, string close)
    {
        var html = string.Concat(Enumerable.Repeat(open, 100_000)) + "deep" + string.Concat(Enumerable.Repeat(close, 100_000));

        var content = HtmlContentParser.Parse(html);

        Assert.True(content.HasUnsupportedContent);
        Assert.Contains("deep", content.ToPlainText());
    }

    [Fact]
    public void HostileNesting_InsidePre_100000Deep_DoesNotCrash()
    {
        var html = "<pre>" + string.Concat(Enumerable.Repeat("<span>", 100_000)) + "deep" + string.Concat(Enumerable.Repeat("</span>", 100_000)) + "</pre>";

        var content = HtmlContentParser.Parse(html);

        Assert.Contains("deep", content.ToPlainText());
    }

    [Theory]
    [InlineData("<center><table><tr><td>cell</td></tr></table></center>")]
    [InlineData("<span><table><tr><td>cell</td></tr></table></span>")]
    [InlineData("<a href=\"https://x.example/\"><table><tr><td>cell</td></tr></table></a>")]
    [InlineData("<font><table><tbody><tr><th>cell</th></tr></tbody></table></font>")]
    public void TableInInlineContext_IsFlagged_TextKept(string html)
    {
        var content = HtmlContentParser.Parse(html);

        Assert.True(content.HasUnsupportedContent);
        Assert.Contains("cell", content.ToPlainText());
    }

    [Fact]
    public void DuplicateImages_AreListedOnce()
    {
        var content = HtmlContentParser.Parse("""<img src="https://x.example/a.png" alt="one"><img src="https://x.example/a.png" alt="two">""");

        Assert.Equal(new RichImage("https://x.example/a.png", "one"), Assert.Single(content.Images));
    }

    [Fact]
    public void UppercaseTags_AreRecognised()
    {
        var content = HtmlContentParser.Parse("""<P>Hi <STRONG>there</STRONG> <A HREF="https://x.example/">link</A></P><BLOCKQUOTE><P>q</P></BLOCKQUOTE>""");

        var paragraph = Assert.IsType<RichParagraph>(content.Blocks[0]);
        Assert.Equal(new RichText("there", RichStyle.Bold), paragraph.Inlines[1]);
        Assert.IsType<RichLink>(paragraph.Inlines[3]);
        Assert.IsType<RichQuote>(content.Blocks[1]);
    }

    [Fact]
    public void ParagraphInsideLink_KeepsTheText()
    {
        var content = HtmlContentParser.Parse("""<a href="https://x.example/"><p>inside</p></a>""");

        Assert.Equal("inside", content.ToPlainText());
    }

    [Fact]
    public void SchemeRelativeUrl_WithBase_ResolvesToHttps()
    {
        var content = HtmlContentParser.Parse("""<p><a href="//cdn.example/x">l</a></p><img src="//cdn.example/i.png">""", PostUrl);

        Assert.Equal("https://cdn.example/x", Assert.IsType<RichLink>(Assert.Single(SingleParagraph(content).Inlines)).Href);
        Assert.Equal("https://cdn.example/i.png", Assert.Single(content.Images).Url);
    }

    [Theory]
    [InlineData("<p>what we're <em>for</em> is more important</p>")]
    [InlineData("<p>what we're <em>for</em>\n is more important</p>")]
    [InlineData("<p>what we're <i>for</i> is more important</p>")]
    public void Whitespace_AroundInlineElements_IsKept(string html)
    {
        var inlines = SingleParagraph(HtmlContentParser.Parse(html)).Inlines;

        Assert.Equal("what we're for is more important", string.Concat(inlines.OfType<RichText>().Select(t => t.Text)));
        Assert.Contains(new RichText("for", RichStyle.Italic), inlines);
    }

    [Fact]
    public void Whitespace_BetweenAdjacentInlineElements_IsKept()
    {
        var inlines = SingleParagraph(HtmlContentParser.Parse("<p><em>a</em> <strong>b</strong> <a href=\"https://x.example/\">c</a> d</p>")).Inlines;

        Assert.Equal("a b ", string.Concat(inlines.OfType<RichText>().Select(t => t.Text)).Substring(0, 4));
        Assert.Equal(" d", ((RichText)inlines[^1]).Text);
    }
}