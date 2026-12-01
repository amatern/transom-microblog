using System.Text.Json.Nodes;

using HtmlAgilityPack;

namespace Transom.App.Spike;

internal sealed record SpikeItem(string Id, string Html, string Name, string Username, string? Avatar);

/// <summary>Spike only. Items come from the captured files, never the network, so timings measure rendering.</summary>
internal static class SpikeData
{
    public static List<SpikeItem> Load()
    {
        var real = new List<SpikeItem>();
        for (var i = 0; i < 5; i++)
        {
            var path = Path.Combine(SpikePaths.Root, $"timeline-{i}.json");
            if (!File.Exists(path))
            {
                continue;
            }

            foreach (var it in JsonNode.Parse(File.ReadAllText(path))!["items"]!.AsArray())
            {
                var a = it!["author"];
                var av = a?["avatar"]?.ToString();
                real.Add(new SpikeItem(
                    it["id"]!.ToString(),
                    it["content_html"]?.ToString() ?? "",
                    a?["name"]?.ToString() ?? "",
                    a?["_microblog"]?["username"]?.ToString() ?? "",
                    string.IsNullOrWhiteSpace(av) ? null : av));
            }
        }

        var imgs = real.SelectMany(r => ImgSrcs(r.Html)).Distinct().Take(3).ToList();
        while (imgs.Count < 3)
        {
            imgs.Add("https://example.invalid/none.jpg");
        }

        var avatar = real.FirstOrDefault(r => r.Avatar is not null)?.Avatar ?? "";
        var longText = string.Concat(Enumerable.Range(1, 60).Select(n => $"<p>Paragraph {n}: the quick brown fox jumps over the lazy dog, again and again, to make a very long post that needs scrolling inside the list. </p>"));
        var samples = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Spike", "SpikeSamples.html"))
            .Replace("{{IMG1}}", imgs[0]).Replace("{{IMG2}}", imgs[1]).Replace("{{IMG3}}", imgs[2])
            .Replace("{{AV}}", avatar).Replace("{{LONG}}", longText);
        var doc = new HtmlDocument();
        doc.LoadHtml(samples);
        var sampleItems = doc.DocumentNode.SelectNodes("//article")!.Select((n, i) => new SpikeItem(
            "sample-" + i,
            n.InnerHtml,
            n.GetAttributeValue("data-author", ""),
            n.GetAttributeValue("data-user", ""),
            string.IsNullOrWhiteSpace(n.GetAttributeValue("data-avatar", "")) ? null : n.GetAttributeValue("data-avatar", ""))).ToList();

        sampleItems.AddRange(real);
        return sampleItems;
    }

    public static IEnumerable<string> ImgSrcs(string html)
    {
        var doc = new HtmlDocument();
        doc.LoadHtml(html);
        return doc.DocumentNode.Descendants("img").Select(n => n.GetAttributeValue("src", "")).Where(s => s.StartsWith("http"));
    }
}
