using System.Text.Json;
using System.Text.Json.Serialization;

namespace Docket.Core.PocketBase.Models;

/// <summary>
/// PocketBase number fields return <c>0</c> when they have no value. For nullable
/// properties, map zero to <see langword="null"/> so "unset" remains distinguishable.
/// </summary>
public sealed class PocketBaseNullableIntConverter : JsonConverter<int?>
{
    public override int? Read(
        ref Utf8JsonReader reader,
        Type typeToConvert,
        JsonSerializerOptions options
    )
    {
        if (reader.TokenType == JsonTokenType.Null)
            return null;

        if (reader.TokenType != JsonTokenType.Number)
            throw new JsonException(
                $"Unexpected token '{reader.TokenType}' when reading a number."
            );

        var value = reader.GetInt32();
        return value == 0 ? null : value;
    }

    public override void Write(Utf8JsonWriter writer, int? value, JsonSerializerOptions options)
    {
        if (value is null)
            writer.WriteNullValue();
        else
            writer.WriteNumberValue(value.Value);
    }
}
