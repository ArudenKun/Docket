using System.Text.Json;
using AutoInterfaceAttributes;
using Docket.Core.PocketBase.Filters;
using Docket.Core.PocketBase.Models;
using PocketBase.SDK.Abstractions;
using Volo.Abp.DependencyInjection;
using PbFileOptions = PocketBase.SDK.Abstractions.FileOptions;

namespace Docket.Core.Kanban;

[AutoInterface]
internal sealed class KanbanService : IKanbanService, ISingletonDependency
{
    private const string LanesCollection = "lanes";
    private const string TasksCollection = "tasks";
    private const string AttachmentsField = "attachments";

    private readonly IPocketBaseClient _pocketBaseClient;

    public KanbanService(IPocketBaseClient pocketBaseClient)
    {
        _pocketBaseClient = pocketBaseClient;
    }

    // -------------------------------------------------------------------------
    // Board
    // -------------------------------------------------------------------------

    public async Task<KanbanBoard> GetBoardAsync(
        KanbanTaskQuery? query = null,
        CancellationToken cancellationToken = default
    )
    {
        var lanesTask = GetLanesAsync(cancellationToken);
        var tasksTask = GetTasksAsync(query, cancellationToken);

        await Task.WhenAll(lanesTask, tasksTask).ConfigureAwait(false);

        return new KanbanBoard(
            await lanesTask.ConfigureAwait(false),
            await tasksTask.ConfigureAwait(false)
        );
    }

    // -------------------------------------------------------------------------
    // Lanes
    // -------------------------------------------------------------------------

    public Task<List<KanbanLane>> GetLanesAsync(CancellationToken cancellationToken = default) =>
        GetAllAsync<KanbanLane>(
            LanesCollection,
            sort: "order,created",
            cancellationToken: cancellationToken
        );

    public async Task<KanbanLane> GetLaneAsync(
        string laneId,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(laneId);

        var record = await _pocketBaseClient
            .Collection(LanesCollection)
            .GetOneAsync(laneId, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        return record.ToModel<KanbanLane>();
    }

    public async Task<KanbanLane> CreateLaneAsync(
        CreateLaneRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Title);

        var order = request.Order
            ?? await GetNextLaneOrderAsync(cancellationToken).ConfigureAwait(false);

        var body = new Dictionary<string, object?>
        {
            ["title"] = request.Title.Trim(),
            ["order"] = order,
            ["color"] = request.Color,
            ["wip_limit"] = request.WipLimit,
            ["user"] = _pocketBaseClient.AuthStore.Record?.Id
        };

        var record = await _pocketBaseClient
            .Collection(LanesCollection)
            .CreateAsync(body, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        return record.ToModel<KanbanLane>();
    }

    public async Task<KanbanLane> UpdateLaneAsync(
        string laneId,
        UpdateLaneRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(laneId);
        ArgumentNullException.ThrowIfNull(request);

        var body = new Dictionary<string, object?>();
        if (request.Title is not null)
            body["title"] = request.Title.Trim();
        if (request.Order.HasValue)
            body["order"] = request.Order.Value;
        if (request.Color is not null)
            body["color"] = request.Color;

        if (request.ClearWipLimit)
            body["wip_limit"] = null;
        else if (request.WipLimit.HasValue)
            body["wip_limit"] = request.WipLimit.Value;

        if (body.Count == 0)
            return await GetLaneAsync(laneId, cancellationToken).ConfigureAwait(false);

        var record = await _pocketBaseClient
            .Collection(LanesCollection)
            .UpdateAsync(laneId, body, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        return record.ToModel<KanbanLane>();
    }

    public async Task ReorderLanesAsync(
        IReadOnlyList<string> orderedLaneIds,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(orderedLaneIds);
        if (orderedLaneIds.Count == 0)
            return;

        if (orderedLaneIds.Distinct(StringComparer.Ordinal).Count() != orderedLaneIds.Count)
            throw new ArgumentException("Lane IDs must be unique.", nameof(orderedLaneIds));

        var existingLanes = (
            await GetLanesAsync(cancellationToken).ConfigureAwait(false)
        ).ToDictionary(l => l.Id, StringComparer.Ordinal);

        for (var i = 0; i < orderedLaneIds.Count; i++)
        {
            if (!existingLanes.ContainsKey(orderedLaneIds[i]))
                throw new KeyNotFoundException($"Lane '{orderedLaneIds[i]}' was not found.");
        }

        var batch = _pocketBaseClient.CreateBatch();
        var lanesBatch = batch.Collection(LanesCollection);
        var hasChanges = false;

        for (var i = 0; i < orderedLaneIds.Count; i++)
        {
            var lane = existingLanes[orderedLaneIds[i]];
            if (lane.Order == i)
                continue;

            lanesBatch.Update(lane.Id, new { order = i });
            hasChanges = true;
        }

        if (hasChanges)
            await batch.SendAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteLaneAsync(
        string laneId,
        string? moveTasksToLaneId = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(laneId);

        if (moveTasksToLaneId is null)
        {
            await _pocketBaseClient
                .Collection(LanesCollection)
                .DeleteAsync(laneId, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        if (string.Equals(laneId, moveTasksToLaneId, StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "Target lane for migrated tasks must differ from the lane being deleted.",
                nameof(moveTasksToLaneId)
            );
        }

        await GetLaneAsync(moveTasksToLaneId, cancellationToken).ConfigureAwait(false);

        var tasksToMove = await GetTasksAsync(
                new KanbanTaskQuery(LaneId: laneId),
                cancellationToken
            )
            .ConfigureAwait(false);
        var nextOrder = await GetNextTaskOrderAsync(moveTasksToLaneId, cancellationToken)
            .ConfigureAwait(false);

        var batch = _pocketBaseClient.CreateBatch();
        var tasksBatch = batch.Collection(TasksCollection);

        foreach (var task in tasksToMove)
        {
            tasksBatch.Update(task.Id, new { lane = moveTasksToLaneId, order = nextOrder++ });
        }

        batch.Collection(LanesCollection).Delete(laneId);

        await batch.SendAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    // -------------------------------------------------------------------------
    // Tasks
    // -------------------------------------------------------------------------

    public Task<List<KanbanTask>> GetTasksAsync(
        KanbanTaskQuery? query = null,
        CancellationToken cancellationToken = default
    ) =>
        GetAllAsync<KanbanTask>(
            TasksCollection,
            filter: BuildTaskFilter(query),
            sort: "order,created",
            expand: query?.Expand,
            cancellationToken: cancellationToken
        );

    public async Task<KanbanTask> GetTaskAsync(
        string taskId,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(taskId);

        var record = await _pocketBaseClient
            .Collection(TasksCollection)
            .GetOneAsync(taskId, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        return record.ToModel<KanbanTask>();
    }

    public async Task<KanbanTask> CreateTaskAsync(
        CreateTaskRequest request,
        IReadOnlyList<FileUpload>? attachments = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Title);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.LaneId);

        var order = request.Order
            ?? await GetNextTaskOrderAsync(request.LaneId, cancellationToken).ConfigureAwait(false);

        // Omit null optional fields so multipart serialization doesn't emit empty/literal nulls.
        var body = new Dictionary<string, object?>
        {
            ["title"] = request.Title.Trim(),
            ["lane"] = request.LaneId,
            ["order"] = order,
            ["priority"] = request.Priority,
        };

        if (request.Description is not null)
            body["description"] = request.Description;
        if (request.Tags is { Count: > 0 })
            body["tags"] = request.Tags;
        if (request.AssigneeId is not null)
            body["assignee"] = request.AssigneeId;
        if (request.DueDate.HasValue)
            body["due_date"] = request.DueDate.Value.ToUniversalTime().ToString("O");
        if (attachments is { Count: > 0 })
            body[AttachmentsField] = attachments;

        var record = await _pocketBaseClient
            .Collection(TasksCollection)
            .CreateAsync(body, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        return record.ToModel<KanbanTask>();
    }

    public async Task<KanbanTask> UpdateTaskAsync(
        string taskId,
        UpdateTaskRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(taskId);
        ArgumentNullException.ThrowIfNull(request);

        // Partial dictionary so omitted fields (including existing attachments) remain untouched.
        var body = new Dictionary<string, object?>();
        if (request.Title is not null)
            body["title"] = request.Title.Trim();
        if (request.Description is not null)
            body["description"] = request.Description;
        if (request.LaneId is not null)
            body["lane"] = request.LaneId;
        if (request.Order.HasValue)
            body["order"] = request.Order.Value;
        if (request.Priority is not null)
            body["priority"] = request.Priority;
        if (request.Tags is not null)
            body["tags"] = request.Tags;
        if (request.AssigneeId is not null)
            body["assignee"] = request.AssigneeId;

        if (request.ClearDueDate)
            body["due_date"] = null;
        else if (request.DueDate.HasValue)
            body["due_date"] = request.DueDate.Value.ToUniversalTime().ToString("O");

        if (body.Count == 0)
            return await GetTaskAsync(taskId, cancellationToken).ConfigureAwait(false);

        var record = await _pocketBaseClient
            .Collection(TasksCollection)
            .UpdateAsync(taskId, body, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        return record.ToModel<KanbanTask>();
    }

    public async Task<KanbanTask> MoveTaskAsync(
        string taskId,
        string targetLaneId,
        int newOrder,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(taskId);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetLaneId);

        var task = await GetTaskAsync(taskId, cancellationToken).ConfigureAwait(false);
        var sourceLaneId = task.LaneId;

        var batch = _pocketBaseClient.CreateBatch();
        var tasksBatch = batch.Collection(TasksCollection);
        var hasChanges = false;

        if (string.Equals(sourceLaneId, targetLaneId, StringComparison.Ordinal))
        {
            var laneTasks = await GetTasksAsync(
                    new KanbanTaskQuery(LaneId: sourceLaneId),
                    cancellationToken
                )
                .ConfigureAwait(false);

            laneTasks.RemoveAll(t => t.Id == taskId);
            var insertAt = Math.Clamp(newOrder, 0, laneTasks.Count);
            laneTasks.Insert(insertAt, task);

            for (var i = 0; i < laneTasks.Count; i++)
            {
                var current = laneTasks[i];
                if (current.Order == i)
                    continue;

                tasksBatch.Update(current.Id, new { order = i });
                hasChanges = true;
            }

            if (!hasChanges)
                return task;

            await batch.SendAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            return await GetTaskAsync(taskId, cancellationToken).ConfigureAwait(false);
        }

        await GetLaneAsync(targetLaneId, cancellationToken).ConfigureAwait(false);

        var sourceTasks = await GetTasksAsync(
                new KanbanTaskQuery(LaneId: sourceLaneId),
                cancellationToken
            )
            .ConfigureAwait(false);
        var targetTasks = await GetTasksAsync(
                new KanbanTaskQuery(LaneId: targetLaneId),
                cancellationToken
            )
            .ConfigureAwait(false);

        sourceTasks.RemoveAll(t => t.Id == taskId);
        for (var i = 0; i < sourceTasks.Count; i++)
        {
            if (sourceTasks[i].Order == i)
                continue;

            tasksBatch.Update(sourceTasks[i].Id, new { order = i });
        }

        targetTasks.RemoveAll(t => t.Id == taskId);
        var targetIndex = Math.Clamp(newOrder, 0, targetTasks.Count);
        targetTasks.Insert(targetIndex, task);

        for (var i = 0; i < targetTasks.Count; i++)
        {
            var current = targetTasks[i];
            if (current.Id == taskId)
            {
                tasksBatch.Update(current.Id, new { lane = targetLaneId, order = i });
            }
            else if (current.Order != i)
            {
                tasksBatch.Update(current.Id, new { order = i });
            }
        }

        await batch.SendAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        return await GetTaskAsync(taskId, cancellationToken).ConfigureAwait(false);
    }

    public Task DeleteTaskAsync(string taskId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(taskId);

        return _pocketBaseClient
            .Collection(TasksCollection)
            .DeleteAsync(taskId, cancellationToken: cancellationToken);
    }

    // -------------------------------------------------------------------------
    // File Uploads & Attachments
    // -------------------------------------------------------------------------

    /// <summary>
    /// Appends attachments using PocketBase's "attachments+" modifier so existing files are preserved.
    /// </summary>
    public async Task<KanbanTask> UploadTaskAttachmentsAsync(
        string taskId,
        IReadOnlyList<FileUpload> attachments,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(taskId);
        ArgumentNullException.ThrowIfNull(attachments);

        if (attachments.Count == 0)
            return await GetTaskAsync(taskId, cancellationToken).ConfigureAwait(false);

        var body = new Dictionary<string, object?> { [$"{AttachmentsField}+"] = attachments };

        var record = await _pocketBaseClient
            .Collection(TasksCollection)
            .UpdateAsync(taskId, body, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        return record.ToModel<KanbanTask>();
    }

    /// <summary>
    /// Replaces all existing attachments on a task with the provided files.
    /// </summary>
    public async Task<KanbanTask> ReplaceTaskAttachmentsAsync(
        string taskId,
        IReadOnlyList<FileUpload> attachments,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(taskId);
        ArgumentNullException.ThrowIfNull(attachments);

        var body = new Dictionary<string, object?> { [AttachmentsField] = attachments };

        var record = await _pocketBaseClient
            .Collection(TasksCollection)
            .UpdateAsync(taskId, body, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        return record.ToModel<KanbanTask>();
    }

    /// <summary>
    /// Removes specific attachments using PocketBase's "attachments-" modifier.
    /// </summary>
    public async Task<KanbanTask> RemoveTaskAttachmentsAsync(
        string taskId,
        IReadOnlyList<string> fileNames,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(taskId);
        ArgumentNullException.ThrowIfNull(fileNames);

        if (fileNames.Count == 0)
            return await GetTaskAsync(taskId, cancellationToken).ConfigureAwait(false);

        var body = new Dictionary<string, object?> { [$"{AttachmentsField}-"] = fileNames };

        var record = await _pocketBaseClient
            .Collection(TasksCollection)
            .UpdateAsync(taskId, body, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        return record.ToModel<KanbanTask>();
    }

    public async Task<string> GetAttachmentUrlAsync(
        string taskId,
        string fileName,
        string? thumb = null,
        bool useProtectedToken = false,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(taskId);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);

        var record = await _pocketBaseClient
            .Collection(TasksCollection)
            .GetOneAsync(taskId, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        string? token = null;
        if (useProtectedToken)
        {
            token = await _pocketBaseClient
                .Files.GetTokenAsync(cancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }

        return GetAttachmentUrl(record, fileName, thumb, token);
    }

    public string GetAttachmentUrl(
        RecordModel record,
        string fileName,
        string? thumb = null,
        string? token = null
    )
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);

        return _pocketBaseClient.Files.GetURL(
            record,
            fileName,
            new PbFileOptions { Thumb = thumb, Token = token }
        );
    }

    // -------------------------------------------------------------------------
    // Realtime Subscriptions (SSE)
    // -------------------------------------------------------------------------

    public Task<UnsubscribeFunc> SubscribeToLanesAsync(
        Action<string, RecordModel?> handler,
        string recordId = "*",
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(handler);
        ArgumentException.ThrowIfNullOrWhiteSpace(recordId);

        return _pocketBaseClient
            .Collection(LanesCollection)
            .SubscribeAsync(
                recordId,
                e => handler(e.Action, e.Record),
                cancellationToken: cancellationToken
            );
    }

    public Task<UnsubscribeFunc> SubscribeToTasksAsync(
        Action<string, RecordModel?> handler,
        string recordId = "*",
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(handler);
        ArgumentException.ThrowIfNullOrWhiteSpace(recordId);

        return _pocketBaseClient
            .Collection(TasksCollection)
            .SubscribeAsync(
                recordId,
                e => handler(e.Action, e.Record),
                cancellationToken: cancellationToken
            );
    }

    // -------------------------------------------------------------------------
    // Helpers
    // -------------------------------------------------------------------------

    private async Task<List<T>> GetAllAsync<T>(
        string collectionName,
        string? filter = null,
        string? sort = null,
        string? expand = null,
        int perPage = 200,
        CancellationToken cancellationToken = default
    )
        where T : PocketBaseModel
    {
        var results = new List<T>();
        var page = 1;
        var service = _pocketBaseClient.Collection(collectionName);

        while (true)
        {
            var response = await service
                .GetListAsync(
                    page,
                    perPage,
                    new RecordListOptions
                    {
                        Filter = filter,
                        Sort = sort,
                        Expand = expand,
                    },
                    cancellationToken
                )
                .ConfigureAwait(false);

            results.AddRange(response.Items.Select(record => record.ToModel<T>()));

            if (page >= response.TotalPages || response.Items.Count == 0)
                break;

            page++;
        }

        return results;
    }

    private async Task<int> GetNextLaneOrderAsync(CancellationToken cancellationToken)
    {
        var page = await _pocketBaseClient
            .Collection(LanesCollection)
            .GetListAsync(1, 1, new RecordListOptions { Sort = "-order" }, cancellationToken)
            .ConfigureAwait(false);

        return page.Items.Count == 0 ? 0 : page.Items[0].Get<int>("order") + 1;
    }

    private async Task<int> GetNextTaskOrderAsync(
        string laneId,
        CancellationToken cancellationToken
    )
    {
        var filter = PocketBaseFilterBuilder
            .Create<KanbanTask>()
            .Equal(t => t.LaneId, laneId)
            .Build();

        var page = await _pocketBaseClient
            .Collection(TasksCollection)
            .GetListAsync(
                1,
                1,
                new RecordListOptions { Filter = filter, Sort = "-order" },
                cancellationToken
            )
            .ConfigureAwait(false);

        return page.Items.Count == 0 ? 0 : page.Items[0].Get<int>("order") + 1;
    }

    private static string? BuildTaskFilter(KanbanTaskQuery? query)
    {
        if (query is null)
            return null;

        var filter = PocketBaseFilterBuilder
            .Create<KanbanTask>()
            .When(!string.IsNullOrWhiteSpace(query.LaneId), f =>
                f.Equal(t => t.LaneId, query.LaneId!)
            )
            .When(!string.IsNullOrWhiteSpace(query.Priority), f =>
                f.Equal(t => t.Priority, query.Priority!)
            )
            .When(!string.IsNullOrWhiteSpace(query.AssigneeId), f =>
                f.Equal(t => t.AssigneeId, query.AssigneeId!)
            )
            // `tags` is a JSON field, so PocketBase treats it as a single serialized value.
            // Match the quoted JSON string to avoid substring matches such as "urgent" in "not-urgent".
            .When(!string.IsNullOrWhiteSpace(query.Tag), f =>
                f.AnyContains(t => t.Tags, JsonSerializer.Serialize(query.Tag!))
            )
            .When(query.DueAfter.HasValue || query.DueBefore.HasValue, f =>
                f.IsNotEmpty(t => t.DueDate)
            )
            .When(query.DueAfter.HasValue, f =>
                f.GreaterThanOrEqual(t => t.DueDate, query.DueAfter!.Value)
            )
            .When(query.DueBefore.HasValue, f =>
                f.LessThanOrEqual(t => t.DueDate, query.DueBefore!.Value)
            )
            .When(!string.IsNullOrWhiteSpace(query.Search), f =>
            {
                var term = query.Search!.Trim();
                f.AndGroup(g =>
                    g.Contains(t => t.Title, term).Or().Contains(t => t.Description, term)
                );
            })
            .Build();

        return string.IsNullOrWhiteSpace(filter) ? null : filter;
    }
}
