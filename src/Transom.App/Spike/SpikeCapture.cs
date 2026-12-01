using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;

using Transom.App.Services;
using Transom.Core.Credentials;

namespace Transom.App.Spike;

/// <summary>Spike only, never merged. Fetches real timeline JSON with the stored token and saves it
/// OUTSIDE the repo (<see cref="SpikePaths.Root"/>). The token is never logged or written;
/// findings.json holds structure only (types, key names, counts), not post text.</summary>
internal static class SpikeCapture
{
    public static async Task RunAsync()
    {
        Directory.CreateDirectory(SpikePaths.Root);
        var findings = new JsonObject();
        try
        {
            var token = new PasswordVaultCredentialStore().TryGet(CredentialAccounts.Default);
            if (string.IsNullOrEmpty(token))
            {
                findings["error"] = "No stored token: sign in under Settings first.";
                return;
            }

            using var http = new HttpClient { BaseAddress = new Uri("https://micro.blog") };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Transom/0.1 (+https://github.com/amatern/transom-microblog)");
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

            // username, in memory only
            string? username = null;
            using (var verify = await http.PostAsync("/account/verify", new FormUrlEncodedContent([new("token", token)])))
            {
                findings["verifyStatus"] = (int)verify.StatusCode;
                if (verify.IsSuccessStatusCode)
                {
                    username = JsonNode.Parse(await verify.Content.ReadAsStringAsync())?["username"]?.GetValue<string>();
                }
            }

            // five pages of the timeline via before_id
            string? before = null;
            var pageIds = new List<List<string>>();
            for (var i = 0; i < 5; i++)
            {
                var url = "/posts/timeline?count=40" + (before is null ? "" : "&before_id=" + before);
                var (body, resp) = await GetAsync(http, url);
                await File.WriteAllTextAsync(Path.Combine(SpikePaths.Root, $"timeline-{i}.json"), body);
                if (i == 0)
                {
                    findings["timelineHeaders"] = HeaderSummary(resp);
                }

                var ids = Ids(body);
                pageIds.Add(ids);
                if (ids.Count == 0)
                {
                    break;
                }

                before = ids[^1];
            }

            findings["timelinePageSizes"] = new JsonArray(pageIds.Select(p => (JsonNode)p.Count).ToArray());
            var all = pageIds.SelectMany(p => p).ToList();
            findings["timelineDuplicateIdsAcrossPages"] = all.Count - all.Distinct().Count();

            // Q3: since_id semantics. Items 0-2 (newest) or 7-9 (right after item 10)?
            if (pageIds.Count > 0 && pageIds[0].Count > 11)
            {
                var p0 = pageIds[0];
                var (body, _) = await GetAsync(http, $"/posts/timeline?count=3&since_id={p0[10]}");
                var got = Ids(body);
                findings["sinceId"] = new JsonObject
                {
                    ["sinceItemIndexInPage0"] = 10,
                    ["returnedIndexesInPage0"] = new JsonArray(got.Select(g => (JsonNode)p0.IndexOf(g)).ToArray()),
                    ["returnedCount"] = got.Count,
                    ["note"] = "indexes 0-2 = the NEWEST posts newer than the id; 7-9 = the posts right after it; -1 = not on page 0",
                };
                await File.WriteAllTextAsync(Path.Combine(SpikePaths.Root, "probe-since.json"), body);

                // since_id of the newest item: should be empty
                var (body2, _) = await GetAsync(http, $"/posts/timeline?count=3&since_id={p0[0]}");
                findings["sinceNewestReturnedCount"] = Ids(body2).Count;
            }

            // Q5: max count
            foreach (var count in new[] { 100, 200 })
            {
                var (body, _) = await GetAsync(http, $"/posts/timeline?count={count}");
                findings[$"count{count}Returned"] = Ids(body).Count;
            }

            // Q4: end of feed on the user's own posts
            if (username is not null)
            {
                string? b = null;
                var sizes = new List<int>();
                var seen = new HashSet<string>();
                var repeated = false;
                for (var i = 0; i < 80; i++)
                {
                    var url = $"/posts/{Uri.EscapeDataString(username)}?count=40" + (b is null ? "" : "&before_id=" + b);
                    var (body, _) = await GetAsync(http, url);
                    if (i == 0)
                    {
                        await File.WriteAllTextAsync(Path.Combine(SpikePaths.Root, "mine.json"), body);
                    }

                    var ids = Ids(body);
                    sizes.Add(ids.Count);
                    if (ids.Count == 0)
                    {
                        break;
                    }

                    if (ids.All(seen.Contains))
                    {
                        repeated = true;
                        break;
                    }

                    foreach (var id in ids)
                    {
                        seen.Add(id);
                    }

                    b = ids[^1];
                }

                findings["endOfFeed"] = new JsonObject
                {
                    ["pageSizes"] = new JsonArray(sizes.Select(s => (JsonNode)s).ToArray()),
                    ["endedWithEmptyItems"] = sizes.Count > 0 && sizes[^1] == 0,
                    ["endedByRepeatingAPage"] = repeated,
                    ["totalDistinctPosts"] = seen.Count,
                };
            }
            else
            {
                findings["endOfFeed"] = "skipped: no username from /account/verify";
            }

            // Extra end-of-feed probes: a cursor older than everything, and whether /posts/<user> pages at all.
            {
                var (b1, _) = await GetAsync(http, "/posts/timeline?count=40&before_id=1");
                var probes = new JsonObject { ["timelineBeforeId1Count"] = Ids(b1).Count };
                var oldest = pageIds.Count > 0 && pageIds[^1].Count > 0 ? pageIds[^1][^1] : null;
                if (oldest is not null)
                {
                    var (b2, _) = await GetAsync(http, $"/posts/timeline?count=40&before_id={oldest}");
                    var next = Ids(b2);
                    probes["timelineAfterOldestCaptured"] = next.Count;
                }

                if (username is not null)
                {
                    var (m0, _) = await GetAsync(http, $"/posts/{Uri.EscapeDataString(username)}");
                    var m0Ids = Ids(m0);
                    probes["userPostsNoParamsCount"] = m0Ids.Count;
                    if (m0Ids.Count > 5)
                    {
                        var (m1, _) = await GetAsync(http, $"/posts/{Uri.EscapeDataString(username)}?before_id={m0Ids[4]}");
                        var m1Ids = Ids(m1);
                        probes["userPostsBeforeFifthCount"] = m1Ids.Count;
                        probes["userPostsBeforeFifthFirstIndexInPage0"] = m1Ids.Count > 0 ? m0Ids.IndexOf(m1Ids[0]) : -2;
                        var (m2, _) = await GetAsync(http, $"/posts/{Uri.EscapeDataString(username)}?count=5");
                        probes["userPostsCount5Returned"] = Ids(m2).Count;
                    }
                }

                findings["extraProbes"] = probes;
            }

            // Q1/Q2: shape, structure only
            findings["shape"] = Shape(pageIds.Count);
        }
        catch (Exception ex)
        {
            findings["error"] = ex.GetType().Name + ": " + ex.Message;
        }
        finally
        {
            await File.WriteAllTextAsync(
                Path.Combine(SpikePaths.Root, "findings.json"),
                findings.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }
    }

    private static async Task<(string Body, HttpResponseMessage Resp)> GetAsync(HttpClient http, string url)
    {
        var resp = await http.GetAsync(url);
        var body = await resp.Content.ReadAsStringAsync();
        if (!resp.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"GET {url.Split('?')[0]} -> {(int)resp.StatusCode}");
        }

        return (body, resp);
    }

    private static List<string> Ids(string body)
    {
        var items = JsonNode.Parse(body)?["items"]?.AsArray();
        return items is null
            ? []
            : items.Select(i => i?["id"]?.ToString() ?? "").Where(s => s.Length > 0).ToList();
    }

    private static JsonObject HeaderSummary(HttpResponseMessage resp)
    {
        var names = resp.Headers.Select(h => h.Key).Concat(resp.Content.Headers.Select(h => h.Key)).ToArray();
        var o = new JsonObject
        {
            ["status"] = (int)resp.StatusCode,
            ["headerNames"] = new JsonArray(names.Select(n => (JsonNode)n).ToArray()),
        };
        foreach (var h in resp.Headers.Where(h => h.Key.Contains("rate", StringComparison.OrdinalIgnoreCase) || h.Key.Equals("Retry-After", StringComparison.OrdinalIgnoreCase)))
        {
            o[h.Key] = string.Join(",", h.Value);
        }

        return o;
    }

    private static JsonObject Shape(int pages)
    {
        var idTypes = new SortedSet<string>();
        var itemKeys = new SortedSet<string>();
        var authorKeys = new SortedSet<string>();
        var authorMbKeys = new SortedSet<string>();
        var mbItemKeys = new SortedSet<string>();
        var avatar = new SortedDictionary<string, int>();
        var imgAttrs = new SortedSet<string>();
        var imgParents = new SortedDictionary<string, int>();
        var tags = new SortedDictionary<string, int>();
        string? dateSample = null;
        for (var p = 0; p < pages; p++)
        {
            var path = Path.Combine(SpikePaths.Root, $"timeline-{p}.json");
            if (!File.Exists(path))
            {
                continue;
            }

            foreach (var it in JsonNode.Parse(File.ReadAllText(path))!["items"]!.AsArray())
            {
                idTypes.Add(it!["id"]!.GetValueKind().ToString());
                foreach (var k in it.AsObject().Select(kv => kv.Key))
                {
                    itemKeys.Add(k);
                }

                foreach (var k in (it["_microblog"]?.AsObject() ?? []).Select(kv => kv.Key))
                {
                    mbItemKeys.Add(k);
                }

                var a = it["author"]?.AsObject();
                foreach (var k in (a ?? []).Select(kv => kv.Key))
                {
                    authorKeys.Add(k);
                }

                foreach (var k in (a?["_microblog"]?.AsObject() ?? []).Select(kv => kv.Key))
                {
                    authorMbKeys.Add(k);
                }

                var av = a?["avatar"];
                var state = a is null ? "no author" : av is null ? "missing" : string.IsNullOrWhiteSpace(av.ToString()) ? "empty" : "present";
                avatar[state] = avatar.GetValueOrDefault(state) + 1;

                dateSample ??= it["date_published"]?.ToString() is { Length: > 0 } d ? System.Text.RegularExpressions.Regex.Replace(d, "[0-9]", "9") : null;

                var doc = new HtmlAgilityPack.HtmlDocument();
                doc.LoadHtml(it["content_html"]?.ToString() ?? "");
                foreach (var n in doc.DocumentNode.Descendants().Where(n => n.NodeType == HtmlAgilityPack.HtmlNodeType.Element))
                {
                    tags[n.Name] = tags.GetValueOrDefault(n.Name) + 1;
                    if (n.Name == "img")
                    {
                        foreach (var at in n.Attributes)
                        {
                            imgAttrs.Add(at.Name);
                        }

                        var par = n.ParentNode?.Name ?? "(none)";
                        imgParents[par] = imgParents.GetValueOrDefault(par) + 1;
                    }
                }
            }
        }

        static JsonArray Arr(IEnumerable<string> s) => new(s.Select(x => (JsonNode)x).ToArray());
        static JsonObject Map(SortedDictionary<string, int> d)
        {
            var o = new JsonObject();
            foreach (var kv in d)
            {
                o[kv.Key] = kv.Value;
            }

            return o;
        }

        return new JsonObject
        {
            ["idJsonKinds"] = Arr(idTypes),
            ["itemKeys"] = Arr(itemKeys),
            ["itemMicroblogKeys"] = Arr(mbItemKeys),
            ["authorKeys"] = Arr(authorKeys),
            ["authorMicroblogKeys"] = Arr(authorMbKeys),
            ["avatarStates"] = Map(avatar),
            ["datePublishedShape"] = dateSample,
            ["htmlTagCounts"] = Map(tags),
            ["imgAttributes"] = Arr(imgAttrs),
            ["imgParentTags"] = Map(imgParents),
        };
    }
}

internal static class SpikePaths
{
    /// <summary>Outside the repo on purpose: the captures contain other people's posts.</summary>
    public static string Root => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "transom-spike");
}
