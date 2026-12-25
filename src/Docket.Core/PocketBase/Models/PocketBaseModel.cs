using System.Text.Json.Serialization;
using PocketBase.SDK.Abstractions;

namespace Docket.Core.PocketBase.Models;

/// <summary>
/// Base class for typed PocketBase records. Keeps a reference to the source
/// <see cref="RecordModel"/> that the model was deserialized from.
/// </summary>
public abstract class PocketBaseModel
{
    [JsonPropertyName("id")]
    public string Id { get; init; } = string.Empty;

    [JsonPropertyName("collectionId")]
    public string CollectionId { get; init; } = string.Empty;

    [JsonPropertyName("collectionName")]
    public string CollectionName { get; init; } = string.Empty;

    [JsonPropertyName("created")]
    [JsonConverter(typeof(PocketBaseDateTimeOffsetConverter))]
    public DateTimeOffset Created { get; init; }

    [JsonPropertyName("updated")]
    [JsonConverter(typeof(PocketBaseDateTimeOffsetConverter))]
    public DateTimeOffset Updated { get; init; }

    /// <summary>
    /// The source record this model was deserialized from. Set by
    /// <see cref="PocketBaseModelExtensions.ToModel{T}"/>.
    /// </summary>
    [JsonIgnore]
    public RecordModel? Record { get; private set; }

    internal void AttachRecord(RecordModel record)
    {
        ArgumentNullException.ThrowIfNull(record);
        Record = record;
    }

    /// <summary>
    /// Reads a raw field value from the attached <see cref="RecordModel"/>.
    /// </summary>
    public T Get<T>(string fieldNameOrPath, T defaultValue = default!)
    {
        if (Record is null)
            throw new InvalidOperationException(
                $"{GetType().Name} has no attached RecordModel. Deserialize it from a record with ToModel<T>()."
            );

        return Record.Get(fieldNameOrPath, defaultValue);
    }
}
