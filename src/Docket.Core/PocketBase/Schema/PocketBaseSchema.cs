using System.Text.Json.Nodes;

namespace Docket.Core.PocketBase.Schema;

public enum PocketBaseFieldType
{
    Text,
    Number,
    Bool,
    Date,
    Json,
    Select,
    Relation,
    File,
}

internal static class PocketBaseSchemaJson
{
    public static string ToWireType(this PocketBaseCollectionType type) =>
        type switch
        {
            PocketBaseCollectionType.Base => "base",
            PocketBaseCollectionType.Auth => "auth",
            PocketBaseCollectionType.View => "view",
            _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
        };

    public static string ToWireType(this PocketBaseFieldType type) =>
        type switch
        {
            PocketBaseFieldType.Text => "text",
            PocketBaseFieldType.Number => "number",
            PocketBaseFieldType.Bool => "bool",
            PocketBaseFieldType.Date => "date",
            PocketBaseFieldType.Json => "json",
            PocketBaseFieldType.Select => "select",
            PocketBaseFieldType.Relation => "relation",
            PocketBaseFieldType.File => "file",
            _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
        };

    public static JsonArray ToJsonArray(IEnumerable<string> values)
    {
        var array = new JsonArray();
        foreach (var value in values)
            array.Add(JsonValue.Create(value));
        return array;
    }
}

public readonly record struct PocketBaseRuleSetting(bool IsConfigured, string? Value)
{
    public static PocketBaseRuleSetting Unset => default;

    public static PocketBaseRuleSetting Set(string? value) => new(true, value);
}

public sealed record PocketBaseAuthSettings(
    bool? PasswordAuthEnabled,
    IReadOnlyList<string>? IdentityFields
)
{
    public static PocketBaseAuthSettings Unset { get; } = new(null, null);

    public bool IsConfigured => PasswordAuthEnabled is not null || IdentityFields is not null;
}

public sealed class PocketBaseCollectionSchema
{
    public required string Name { get; init; }

    public required Type ModelType { get; init; }

    public PocketBaseCollectionType Type { get; init; } = PocketBaseCollectionType.Base;

    public PocketBaseRuleSetting ListRule { get; init; } = PocketBaseRuleSetting.Unset;

    public PocketBaseRuleSetting ViewRule { get; init; } = PocketBaseRuleSetting.Unset;

    public PocketBaseRuleSetting CreateRule { get; init; } = PocketBaseRuleSetting.Unset;

    public PocketBaseRuleSetting UpdateRule { get; init; } = PocketBaseRuleSetting.Unset;

    public PocketBaseRuleSetting DeleteRule { get; init; } = PocketBaseRuleSetting.Unset;

    public PocketBaseRuleSetting AuthRule { get; init; } = PocketBaseRuleSetting.Unset;

    public PocketBaseRuleSetting ManageRule { get; init; } = PocketBaseRuleSetting.Unset;

    public PocketBaseAuthSettings Auth { get; init; } = PocketBaseAuthSettings.Unset;

    public string? ViewQuery { get; init; }

    public IReadOnlyList<PocketBaseFieldSchema> Fields { get; init; } = [];

    public IEnumerable<string> RelationTargets =>
        Fields.OfType<PocketBaseRelationFieldSchema>()
            .Select(relationField => relationField.TargetCollection);
}

public abstract class PocketBaseFieldSchema
{
    public required string Name { get; init; }

    public bool Required { get; init; }

    public bool Hidden { get; init; }

    public bool Presentable { get; init; }

    public abstract PocketBaseFieldType FieldType { get; }

    public string WireType => FieldType.ToWireType();

    public JsonObject ToJson(string? relationCollectionId = null)
    {
        var json = new JsonObject
        {
            ["name"] = Name,
            ["type"] = WireType,
            ["required"] = Required,
            ["presentable"] = Presentable,
            ["hidden"] = Hidden,
        };

        AddOptions(json, relationCollectionId);
        return json;
    }

    protected abstract void AddOptions(JsonObject target, string? relationCollectionId);
}

public sealed class PocketBaseTextFieldSchema : PocketBaseFieldSchema
{
    public override PocketBaseFieldType FieldType => PocketBaseFieldType.Text;

    public int Min { get; init; }

    public int Max { get; init; }

    public string Pattern { get; init; } = string.Empty;

    protected override void AddOptions(JsonObject target, string? relationCollectionId)
    {
        target["min"] = Min;
        target["max"] = Max;
        target["pattern"] = Pattern;
    }
}

public sealed class PocketBaseNumberFieldSchema : PocketBaseFieldSchema
{
    public override PocketBaseFieldType FieldType => PocketBaseFieldType.Number;

    public double? Min { get; init; }

    public double? Max { get; init; }

    public bool OnlyInt { get; init; }

    protected override void AddOptions(JsonObject target, string? relationCollectionId)
    {
        target["min"] = Min is { } min ? JsonValue.Create(min) : null;
        target["max"] = Max is { } max ? JsonValue.Create(max) : null;
        target["onlyInt"] = OnlyInt;
    }
}

public sealed class PocketBaseBoolFieldSchema : PocketBaseFieldSchema
{
    public override PocketBaseFieldType FieldType => PocketBaseFieldType.Bool;

    protected override void AddOptions(JsonObject target, string? relationCollectionId) { }
}

public sealed class PocketBaseDateFieldSchema : PocketBaseFieldSchema
{
    public override PocketBaseFieldType FieldType => PocketBaseFieldType.Date;

    public string? Min { get; init; }

    public string? Max { get; init; }

    protected override void AddOptions(JsonObject target, string? relationCollectionId)
    {
        target["min"] = Min ?? string.Empty;
        target["max"] = Max ?? string.Empty;
    }
}

public sealed class PocketBaseJsonFieldSchema : PocketBaseFieldSchema
{
    public override PocketBaseFieldType FieldType => PocketBaseFieldType.Json;

    public int MaxSize { get; init; }

    protected override void AddOptions(JsonObject target, string? relationCollectionId)
    {
        target["maxSize"] = MaxSize;
    }
}

public sealed class PocketBaseSelectFieldSchema : PocketBaseFieldSchema
{
    public override PocketBaseFieldType FieldType => PocketBaseFieldType.Select;

    public IReadOnlyList<string> Values { get; init; } = [];

    public int MaxSelect { get; init; } = 1;

    protected override void AddOptions(JsonObject target, string? relationCollectionId)
    {
        target["values"] = PocketBaseSchemaJson.ToJsonArray(Values);
        target["maxSelect"] = MaxSelect;
    }
}

public sealed class PocketBaseRelationFieldSchema : PocketBaseFieldSchema
{
    public override PocketBaseFieldType FieldType => PocketBaseFieldType.Relation;

    public required string TargetCollection { get; init; }

    public int MaxSelect { get; init; } = 1;

    public bool CascadeDelete { get; init; }

    protected override void AddOptions(JsonObject target, string? relationCollectionId)
    {
        if (string.IsNullOrEmpty(relationCollectionId))
            throw new InvalidOperationException(
                $"Relation field '{Name}' requires a resolved target collection id for '{TargetCollection}'."
            );

        target["collectionId"] = relationCollectionId;
        target["maxSelect"] = MaxSelect;
        target["cascadeDelete"] = CascadeDelete;
    }
}

public sealed class PocketBaseFileFieldSchema : PocketBaseFieldSchema
{
    public override PocketBaseFieldType FieldType => PocketBaseFieldType.File;

    public int MaxSelect { get; init; } = 1;

    public int MaxSize { get; init; }

    public IReadOnlyList<string> MimeTypes { get; init; } = [];

    public IReadOnlyList<string> Thumbs { get; init; } = [];

    public bool Protected { get; init; }

    protected override void AddOptions(JsonObject target, string? relationCollectionId)
    {
        target["maxSelect"] = MaxSelect;
        target["maxSize"] = MaxSize;
        target["mimeTypes"] = PocketBaseSchemaJson.ToJsonArray(MimeTypes);
        target["thumbs"] = PocketBaseSchemaJson.ToJsonArray(Thumbs);
        target["protected"] = Protected;
    }
}
