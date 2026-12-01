using System.Text.Json.Serialization;

using Transom.Core.Models;

namespace Transom.Core.MicroBlog;

[JsonSerializable(typeof(BlogInfo))]
[JsonSerializable(typeof(MicropubConfig))]
[JsonSerializable(typeof(AccountInfo))]
[JsonSerializable(typeof(ApiErrorResponse))]
[JsonSerializable(typeof(PublishResponseBody))]
[JsonSerializable(typeof(JsonFeed))]
public sealed partial class TransomJsonContext : JsonSerializerContext
{
}