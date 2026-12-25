using System.Text.Json.Serialization;

namespace Docket.Core.Kanban;

public sealed record KanbanBoard(IReadOnlyList<KanbanLane> Lanes, IReadOnlyList<KanbanTask> Tasks);

public sealed record KanbanLane
{
    [JsonPropertyName("id")]
    public string Id { get; init; } = string.Empty;

    [JsonPropertyName("collectionId")]
    public string CollectionId { get; init; } = string.Empty;

    [JsonPropertyName("collectionName")]
    public string CollectionName { get; init; } = string.Empty;

    [JsonPropertyName("title")]
    public string Title { get; init; } = string.Empty;

    [JsonPropertyName("order")]
    public int Order { get; init; }

    [JsonPropertyName("color")]
    public string? Color { get; init; }

    [JsonPropertyName("wip_limit")]
    public int? WipLimit { get; init; }

    [JsonPropertyName("created")]
    public DateTimeOffset Created { get; init; }

    [JsonPropertyName("updated")]
    public DateTimeOffset Updated { get; init; }
}

public sealed record KanbanTask
{
    [JsonPropertyName("id")]
    public string Id { get; init; } = string.Empty;

    [JsonPropertyName("collectionId")]
    public string CollectionId { get; init; } = string.Empty;

    [JsonPropertyName("collectionName")]
    public string CollectionName { get; init; } = string.Empty;

    [JsonPropertyName("title")]
    public string Title { get; init; } = string.Empty;

    [JsonPropertyName("description")]
    public string? Description { get; init; }

    [JsonPropertyName("lane")]
    public string LaneId { get; init; } = string.Empty;

    [JsonPropertyName("order")]
    public int Order { get; init; }

    [JsonPropertyName("priority")]
    public string Priority { get; init; } = TaskPriority.Medium;

    [JsonPropertyName("tags")]
    public IReadOnlyList<string> Tags { get; init; } = [];

    [JsonPropertyName("assignee")]
    public string? AssigneeId { get; init; }

    [JsonPropertyName("due_date")]
    public DateTimeOffset? DueDate { get; init; }

    [JsonPropertyName("attachments")]
    public IReadOnlyList<string> Attachments { get; init; } = [];

    [JsonPropertyName("created")]
    public DateTimeOffset Created { get; init; }

    [JsonPropertyName("updated")]
    public DateTimeOffset Updated { get; init; }
}

public static class TaskPriority
{
    public const string Low = "low";
    public const string Medium = "medium";
    public const string High = "high";
    public const string Urgent = "urgent";
}

public sealed record KanbanTaskQuery(
    string? LaneId = null,
    string? Search = null,
    string? Priority = null,
    string? AssigneeId = null,
    string? Tag = null,
    DateTimeOffset? DueAfter = null,
    DateTimeOffset? DueBefore = null,
    string? Expand = null
);

public sealed record CreateLaneRequest(
    string Title,
    int? Order = null,
    string? Color = null,
    int? WipLimit = null
);

public sealed record UpdateLaneRequest(
    string? Title = null,
    int? Order = null,
    string? Color = null,
    int? WipLimit = null,
    bool ClearWipLimit = false
);

public sealed record CreateTaskRequest(
    string Title,
    string LaneId,
    string? Description = null,
    int? Order = null,
    string Priority = TaskPriority.Medium,
    IReadOnlyList<string>? Tags = null,
    string? AssigneeId = null,
    DateTimeOffset? DueDate = null
);

public sealed record UpdateTaskRequest(
    string? Title = null,
    string? Description = null,
    string? LaneId = null,
    int? Order = null,
    string? Priority = null,
    IReadOnlyList<string>? Tags = null,
    string? AssigneeId = null,
    DateTimeOffset? DueDate = null,
    bool ClearDueDate = false
);
