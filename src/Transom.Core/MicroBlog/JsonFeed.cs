using System.Text.Json.Serialization;

namespace Transom.Core.MicroBlog;

/// <summary>A JSON Feed response from Micro.blog's JSON API (SPEC.md §6.3). Wire format only; mapped
/// to <see cref="Models.TimelinePage"/> by <see cref="JsonFeedMapper"/>.</summary>
public sealed record JsonFeed
{
    /// <summary>The feed's posts, newest first.</summary>
    [JsonPropertyName("items")]
    public IReadOnlyList<JsonFeedItem>? Items { get; init; }
}

/// <summary>One JSON Feed item.</summary>
public sealed record JsonFeedItem
{
    /// <summary>Post id; string or number on the wire.</summary>
    [JsonPropertyName("id")]
    [JsonConverter(typeof(StringOrNumberJsonConverter))]
    public string? Id { get; init; }

    /// <summary>Permalink.</summary>
    [JsonPropertyName("url")]
    public string? Url { get; init; }

    /// <summary>Post body as HTML.</summary>
    [JsonPropertyName("content_html")]
    public string? ContentHtml { get; init; }

    /// <summary>ISO 8601 timestamp, kept as text and parsed leniently by the mapper.</summary>
    [JsonPropertyName("date_published")]
    public string? DatePublished { get; init; }

    /// <summary>The post's author.</summary>
    [JsonPropertyName("author")]
    public JsonFeedAuthor? Author { get; init; }
}

/// <summary>A JSON Feed author with Micro.blog's <c>_microblog</c> extension.</summary>
public sealed record JsonFeedAuthor
{
    /// <summary>Display name.</summary>
    [JsonPropertyName("name")]
    public string? Name { get; init; }

    /// <summary>Author's site.</summary>
    [JsonPropertyName("url")]
    public string? Url { get; init; }

    /// <summary>Avatar image URL; may be missing, empty or whitespace.</summary>
    [JsonPropertyName("avatar")]
    public string? Avatar { get; init; }

    /// <summary>Micro.blog-specific author fields.</summary>
    [JsonPropertyName("_microblog")]
    public JsonFeedAuthorMicroBlog? MicroBlog { get; init; }
}

/// <summary>The <c>_microblog</c> object on an author.</summary>
public sealed record JsonFeedAuthorMicroBlog
{
    /// <summary>Micro.blog username, without the @.</summary>
    [JsonPropertyName("username")]
    public string? Username { get; init; }
}