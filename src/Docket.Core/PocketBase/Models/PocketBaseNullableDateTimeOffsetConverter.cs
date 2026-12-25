using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Docket.Core.PocketBase.Models;

/// <summary>
/// PocketBase date fields may be returned as an empty string when unset.
/// This converter maps empty/null values to <see langword="null"/> for nullable properties.
/// </summary>
public sealed class PocketBaseNullableDateTimeOffsetConverter : JsonConverter<DateTimeOffset?>
{
    public override DateTimeOffset? Read(
        ref Utf8JsonReader reader,
        Type typeToConvert,
        JsonSerializerOptions options
    )
    {
        if (reader.TokenType == JsonTokenType.Null)
            return null;

        if (reader.TokenType != JsonTokenType.String)
            throw new JsonException($"Unexpected token '{reader.TokenType}' when reading a date.");

        var value = reader.GetString();
        if (string.IsNullOrWhiteSpace(value))
            return null;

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
        DateTimeOffset? value,
        JsonSerializerOptions options
    )
    {
        if (value is null)
        {
            writer.WriteNullValue();
            return;
        }

        writer.WriteStringValue(
            value.Value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)
        );
    }
}
