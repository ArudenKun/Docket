using System.Text.Json;
using PocketBase.SDK.Abstractions;

namespace Docket.Core.PocketBase.Models;

public static class PocketBaseModelExtensions
{
    /// <summary>
    /// Deserializes a <see cref="RecordModel"/> into a typed model and keeps a
    /// reference to the original record on <see cref="PocketBaseModel.Record"/>.
    /// </summary>
    public static T ToModel<T>(this RecordModel record, JsonSerializerOptions? options = null)
        where T : PocketBaseModel
    {
        ArgumentNullException.ThrowIfNull(record);

        var model = record.ToObject<T>(options)
            ?? throw new JsonException(
                $"Unable to deserialize record '{record.Id}' as {typeof(T).Name}."
            );

        model.AttachRecord(record);
        return model;
    }
}
