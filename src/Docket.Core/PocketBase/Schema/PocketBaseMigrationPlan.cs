namespace Docket.Core.PocketBase.Schema;

public sealed class PocketBaseMigrationOptions
{
    public bool DryRun { get; init; }

    public bool Prune { get; init; }
}

public enum PocketBaseCollectionAction
{
    Unchanged,
    Created,
    Updated,
}

public sealed record PocketBaseSettingChange(string Name, string? OldValue, string? NewValue);

public sealed class PocketBaseCollectionPlan
{
    public required string Name { get; init; }

    public required PocketBaseCollectionType Type { get; init; }

    public PocketBaseCollectionAction Action { get; internal set; }

    public List<string> AddedFields { get; } = [];

    public List<string> UpdatedFields { get; } = [];

    public List<string> RemovedFields { get; } = [];

    /// <summary>
    /// Non-system fields present in PocketBase but not declared by the model.
    /// These are preserved unless pruning is enabled.
    /// </summary>
    public List<string> UndeclaredFields { get; } = [];

    public List<PocketBaseSettingChange> RuleChanges { get; } = [];

    public List<PocketBaseSettingChange> AuthChanges { get; } = [];

    public PocketBaseSettingChange? ViewQueryChange { get; internal set; }
}

public sealed class PocketBaseMigrationPlan
{
    public List<PocketBaseCollectionPlan> Collections { get; } = [];

    public int CreatedCount => Collections.Count(collection => collection.Action == PocketBaseCollectionAction.Created);

    public int UpdatedCount => Collections.Count(collection => collection.Action == PocketBaseCollectionAction.Updated);

    public int UnchangedCount => Collections.Count(collection => collection.Action == PocketBaseCollectionAction.Unchanged);
}
