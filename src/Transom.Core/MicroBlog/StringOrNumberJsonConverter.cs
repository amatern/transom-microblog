using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Transom.Core.MicroBlog;

/// <summary>Reads a JSON string or number as a string. JSON Feed says <c>id</c> is a string (and
/// Micro.blog always sends one), but feeds in the wild send numbers. Any other token (object,
/// array, bool) reads as null instead of throwing, so one malformed item is skipped by
/// <see cref="JsonFeedMapper"/> rather than failing the whole page.</summary>
public sealed class StringOrNumberJsonConverter : JsonConverter<string?>
{
    /// <inheritdoc />
    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.String:
                return reader.GetString();
            case JsonTokenType.Number:
                return reader.TryGetInt64(out var whole)
                    ? whole.ToString(CultureInfo.InvariantCulture)
                    : reader.GetDouble().ToString(CultureInfo.InvariantCulture);
            default:
                reader.Skip();
                return null;
        }
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, string? value, JsonSerializerOptions options)
    {
        if (value is null)
        {
            writer.WriteNullValue();
        }
        else
        {
            writer.WriteStringValue(value);
        }
    }
}