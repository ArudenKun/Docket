using System.Text.Json.Serialization;
using Docket.Core.PocketBase.Models;
using Docket.Core.PocketBase.Schema;

namespace Docket.Core.Kanban;

public sealed record KanbanBoard(IReadOnlyList<KanbanLane> Lanes, IReadOnlyList<KanbanTask> Tasks);

[PocketBaseCollection(
    "lanes",
    ListRule = "user.id = @request.auth.id",
    ViewRule = "user.id = @request.auth.id",
    CreateRule = "@request.auth.id != \"\"",
    UpdateRule = "user.id = @request.auth.id",
    DeleteRule = "user.id = @request.auth.id"
)]
public sealed class KanbanLane : PocketBaseModel
{
    [PocketBaseText(Required = true)]
    [JsonPropertyName("title")]
    public string Title { get; init; } = string.Empty;

    [PocketBaseRelation("users", Required = true)]
    [JsonPropertyName("user")]
    public string UserId { get; init; } = string.Empty;

    [PocketBaseNumber(OnlyInt = true)]
    [JsonPropertyName("order")]
    public int Order { get; init; }

    [PocketBaseText]
    [JsonPropertyName("color")]
    public string? Color { get; init; }

    [PocketBaseNumber(OnlyInt = true)]
    [JsonPropertyName("wip_limit")]
    [JsonConverter(typeof(PocketBaseNullableIntConverter))]
    public int? WipLimit { get; init; }
}

[PocketBaseCollection(
    "tasks",
    ListRule = "lane.user.id = @request.auth.id",
    ViewRule = "lane.user.id = @request.auth.id",
    CreateRule = "@request.auth.id != \"\"",
    UpdateRule = "lane.user.id = @request.auth.id",
    DeleteRule = "lane.user.id = @request.auth.id"
)]
public sealed class KanbanTask : PocketBaseModel
{
    [PocketBaseText(Required = true)]
    [JsonPropertyName("title")]
    public string Title { get; init; } = string.Empty;

    [PocketBaseText]
    [JsonPropertyName("description")]
    public string? Description { get; init; }

    [PocketBaseRelation("lanes", Required = true)]
    [JsonPropertyName("lane")]
    public string LaneId { get; init; } = string.Empty;

    [PocketBaseNumber(OnlyInt = true)]
    [JsonPropertyName("order")]
    public int Order { get; init; }

    [PocketBaseText]
    [JsonPropertyName("priority")]
    public string Priority { get; init; } = TaskPriority.Medium;

    [PocketBaseJson(MaxSize = 2000)]
    [JsonPropertyName("tags")]
    [JsonConverter(typeof(PocketBaseStringListConverter))]
    public IReadOnlyList<string> Tags { get; init; } = [];

    [PocketBaseText]
    [JsonPropertyName("assignee")]
    public string? AssigneeId { get; init; }

    [PocketBaseDate]
    [JsonPropertyName("due_date")]
    [JsonConverter(typeof(PocketBaseNullableDateTimeOffsetConverter))]
    public DateTimeOffset? DueDate { get; init; }

    [PocketBaseFile(MaxSelect = 10, MaxSize = 5 * 1024 * 1024)]
    [JsonPropertyName("attachments")]
    [JsonConverter(typeof(PocketBaseStringListConverter))]
    public IReadOnlyList<string> Attachments { get; init; } = [];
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
