using System.Text.Json;
using System.Text.Json.Serialization;

namespace Docket.Core.PocketBase.Models;

/// <summary>
/// Normalizes PocketBase JSON array values so an unset field (<c>null</c>) maps
/// to an empty list instead of <see langword="null"/>.
/// </summary>
public sealed class PocketBaseStringListConverter : JsonConverter<IReadOnlyList<string>>
{
    public override bool HandleNull => true;

    public override IReadOnlyList<string> Read(
        ref Utf8JsonReader reader,
        Type typeToConvert,
        JsonSerializerOptions options
    )
    {
        if (reader.TokenType == JsonTokenType.Null)
            return [];

        if (reader.TokenType != JsonTokenType.StartArray)
            throw new JsonException(
                $"Unexpected token '{reader.TokenType}' when reading a string list."
            );

        var values = new List<string>();
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndArray)
                return values;

            if (reader.TokenType == JsonTokenType.Null)
            {
                values.Add(string.Empty);
                continue;
            }

            if (reader.TokenType != JsonTokenType.String)
                throw new JsonException($"Unexpected token '{reader.TokenType}' in a string list.");

            values.Add(reader.GetString() ?? string.Empty);
        }

        throw new JsonException("Unexpected end of JSON while reading a string list.");
    }

    public override void Write(
        Utf8JsonWriter writer,
        IReadOnlyList<string> value,
        JsonSerializerOptions options
    )
    {
        writer.WriteStartArray();
        foreach (var item in value)
            writer.WriteStringValue(item);
        writer.WriteEndArray();
    }
}
