using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Docket.Core.PocketBase.Models;

/// <summary>
/// Parses PocketBase date values, which are returned in a space-separated
/// UTC format (for example <c>2026-01-02 03:04:05.000Z</c>).
/// </summary>
public sealed class PocketBaseDateTimeOffsetConverter : JsonConverter<DateTimeOffset>
{
    public override DateTimeOffset Read(
        ref Utf8JsonReader reader,
        Type typeToConvert,
        JsonSerializerOptions options
    )
    {
        if (reader.TokenType != JsonTokenType.String)
            throw new JsonException($"Unexpected token '{reader.TokenType}' when reading a date.");

        var value = reader.GetString();
        if (string.IsNullOrWhiteSpace(value))
            throw new JsonException("PocketBase returned an empty date value.");

        if (
            DateTimeOffset.TryParse(
                value,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal,
                out var parsed
            )
        )
            return parsed;

        throw new JsonException($"The value '{value}' is not a valid PocketBase date.");
    }

    public override void Write(
        Utf8JsonWriter writer,
        DateTimeOffset value,
        JsonSerializerOptions options
    ) =>
        writer.WriteStringValue(
            value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)
        );
}
