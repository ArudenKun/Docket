using System.Text;
using System.Threading.Channels;
using Docket.Core.Kanban;
using PocketBase.SDK;
using PocketBase.SDK.Abstractions;

namespace Docket.Core.Tests.Integration;

public sealed class KanbanServiceIntegrationTests
    : IClassFixture<PocketBaseServerFixture>,
        IAsyncLifetime
{
    private readonly PocketBaseServerFixture _fixture;
    private PocketBaseClient _client = null!;
    private KanbanService _service = null!;

    public KanbanServiceIntegrationTests(PocketBaseServerFixture fixture) => _fixture = fixture;

    public async ValueTask InitializeAsync()
    {
        await _fixture.ResetDataAsync();
        _client = await _fixture.CreateClientAsync();
        _service = new KanbanService(_client);
    }

    public ValueTask DisposeAsync()
    {
        (_client?.Realtime as IDisposable)?.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Lane_crud_persists_fields_auto_order_and_clear_wip_limit()
    {
        var first = await _service.CreateLaneAsync(
            new CreateLaneRequest("  Todo  ", Color: "#112233", WipLimit: 5)
        );

        Assert.Equal("Todo", first.Title);
        Assert.Equal(0, first.Order);
        Assert.Equal("#112233", first.Color);
        Assert.Equal(5, first.WipLimit);
        Assert.NotEqual(default, first.Created);
        Assert.NotEqual(default, first.Updated);
        Assert.NotNull(first.Record);
        Assert.Equal("Todo", first.Get("title", string.Empty));

        var second = await _service.CreateLaneAsync(new CreateLaneRequest("Done"));
        Assert.Equal(1, second.Order);
        Assert.Null(second.WipLimit);

        var fetched = await _service.GetLaneAsync(first.Id);
        Assert.Equal(first.Id, fetched.Id);
        Assert.Equal("Todo", fetched.Title);
        Assert.Equal("#112233", fetched.Color);
        Assert.Equal(5, fetched.WipLimit);
        Assert.NotNull(fetched.Record);

        var lanes = await _service.GetLanesAsync();
        Assert.Equal([first.Id, second.Id], lanes.Select(lane => lane.Id));
        Assert.All(lanes, lane => Assert.NotNull(lane.Record));

        var updated = await _service.UpdateLaneAsync(
            first.Id,
            new UpdateLaneRequest(Title: " In Progress ", Order: 5, Color: "#445566", WipLimit: 3)
        );

        Assert.Equal("In Progress", updated.Title);
        Assert.Equal(5, updated.Order);
        Assert.Equal("#445566", updated.Color);
        Assert.Equal(3, updated.WipLimit);

        var cleared = await _service.UpdateLaneAsync(
            first.Id,
            new UpdateLaneRequest(ClearWipLimit: true)
        );

        Assert.Null(cleared.WipLimit);
        Assert.Equal("In Progress", cleared.Title);
        Assert.Equal(5, cleared.Order);

        var unchanged = await _service.UpdateLaneAsync(first.Id, new UpdateLaneRequest());
        Assert.Equal("In Progress", unchanged.Title);
        Assert.Equal("#445566", unchanged.Color);

        var reordered = await _service.GetLanesAsync();
        Assert.Equal([second.Id, first.Id], reordered.Select(lane => lane.Id));
    }

    [Fact]
    public async Task ReorderLanesAsync_persists_new_order_and_validates_ids()
    {
        var a = await _service.CreateLaneAsync(new CreateLaneRequest("A"));
        var b = await _service.CreateLaneAsync(new CreateLaneRequest("B"));
        var c = await _service.CreateLaneAsync(new CreateLaneRequest("C"));

        await _service.ReorderLanesAsync([c.Id, a.Id, b.Id]);

        var lanes = await _service.GetLanesAsync();
        Assert.Equal([c.Id, a.Id, b.Id], lanes.Select(lane => lane.Id));
        Assert.Equal([0, 1, 2], lanes.Select(lane => lane.Order));

        await Assert.ThrowsAsync<ArgumentException>(() => _service.ReorderLanesAsync([a.Id, a.Id]));
        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            _service.ReorderLanesAsync(["missing-lane"])
        );
    }

    [Fact]
    public async Task DeleteLaneAsync_without_target_deletes_the_lane()
    {
        var lane = await _service.CreateLaneAsync(new CreateLaneRequest("Temporary"));

        await _service.DeleteLaneAsync(lane.Id);

        Assert.Empty(await _service.GetLanesAsync());
        await Assert.ThrowsAsync<PocketBaseException>(() => _service.GetLaneAsync(lane.Id));
    }

    [Fact]
    public async Task DeleteLaneAsync_migrates_tasks_to_target_lane_in_order()
    {
        var source = await _service.CreateLaneAsync(new CreateLaneRequest("Source"));
        var target = await _service.CreateLaneAsync(new CreateLaneRequest("Target"));

        var existing = await _service.CreateTaskAsync(new CreateTaskRequest("Existing", target.Id));
        var first = await _service.CreateTaskAsync(new CreateTaskRequest("First", source.Id));
        var second = await _service.CreateTaskAsync(new CreateTaskRequest("Second", source.Id));

        await _service.DeleteLaneAsync(source.Id, moveTasksToLaneId: target.Id);

        var lanes = await _service.GetLanesAsync();
        Assert.Equal([target.Id], lanes.Select(lane => lane.Id));

        var targetTasks = await _service.GetTasksAsync(new KanbanTaskQuery(LaneId: target.Id));
        Assert.Equal([existing.Id, first.Id, second.Id], targetTasks.Select(task => task.Id));
        Assert.Equal([0, 1, 2], targetTasks.Select(task => task.Order));
        Assert.All(targetTasks, task => Assert.Equal(target.Id, task.LaneId));

        await Assert.ThrowsAsync<PocketBaseException>(() => _service.GetLaneAsync(source.Id));
    }

    [Fact]
    public async Task Task_crud_persists_fields_auto_order_updates_and_due_date_rules()
    {
        var lane = await _service.CreateLaneAsync(new CreateLaneRequest("Lane"));
        var due = new DateTimeOffset(2026, 4, 5, 6, 7, 8, TimeSpan.Zero);

        var full = await _service.CreateTaskAsync(
            new CreateTaskRequest(
                "  Fix bug  ",
                lane.Id,
                Description: "Details",
                Priority: TaskPriority.High,
                Tags: ["bug", "ui"],
                AssigneeId: "user_1",
                DueDate: due
            )
        );

        Assert.Equal("Fix bug", full.Title);
        Assert.Equal(lane.Id, full.LaneId);
        Assert.Equal(0, full.Order);
        Assert.Equal("Details", full.Description);
        Assert.Equal(TaskPriority.High, full.Priority);
        Assert.Equal(["bug", "ui"], full.Tags);
        Assert.Equal("user_1", full.AssigneeId);
        Assert.Equal(due, full.DueDate);
        Assert.Empty(full.Attachments);
        Assert.NotNull(full.Record);
        Assert.Equal("Fix bug", full.Get("title", string.Empty));

        var minimal = await _service.CreateTaskAsync(new CreateTaskRequest("Minimal", lane.Id));
        Assert.Equal(1, minimal.Order);
        Assert.Equal(TaskPriority.Medium, minimal.Priority);
        Assert.True(string.IsNullOrEmpty(minimal.Description));
        Assert.True(string.IsNullOrEmpty(minimal.AssigneeId));
        Assert.Null(minimal.DueDate);
        Assert.Empty(minimal.Attachments);
        Assert.Empty(minimal.Tags);

        var explicitOrder = await _service.CreateTaskAsync(
            new CreateTaskRequest("Explicit", lane.Id, Order: 10)
        );
        Assert.Equal(10, explicitOrder.Order);

        var tasks = await _service.GetTasksAsync(new KanbanTaskQuery(LaneId: lane.Id));
        Assert.Equal([full.Id, minimal.Id, explicitOrder.Id], tasks.Select(task => task.Id));

        var newDue = new DateTimeOffset(2026, 5, 6, 7, 8, 9, TimeSpan.Zero);
        var updated = await _service.UpdateTaskAsync(
            full.Id,
            new UpdateTaskRequest(
                Title: " Updated ",
                Description: "New details",
                Priority: TaskPriority.Urgent,
                Tags: ["x"],
                AssigneeId: "user_2",
                DueDate: newDue
            )
        );

        Assert.Equal("Updated", updated.Title);
        Assert.Equal("New details", updated.Description);
        Assert.Equal(TaskPriority.Urgent, updated.Priority);
        Assert.Equal(["x"], updated.Tags);
        Assert.Equal("user_2", updated.AssigneeId);
        Assert.Equal(newDue, updated.DueDate);
        Assert.Equal(lane.Id, updated.LaneId);
        Assert.Equal(0, updated.Order);

        var cleared = await _service.UpdateTaskAsync(
            full.Id,
            new UpdateTaskRequest(ClearDueDate: true)
        );
        Assert.Null(cleared.DueDate);
        Assert.Equal("Updated", cleared.Title);

        var unchanged = await _service.UpdateTaskAsync(full.Id, new UpdateTaskRequest());
        Assert.Equal("Updated", unchanged.Title);
        Assert.Equal("New details", unchanged.Description);
        Assert.Equal("user_2", unchanged.AssigneeId);
    }

    [Fact]
    public async Task GetTasksAsync_filters_by_query_fields_and_expands_lane()
    {
        var laneA = await _service.CreateLaneAsync(new CreateLaneRequest("Lane A"));
        var laneB = await _service.CreateLaneAsync(new CreateLaneRequest("Lane B"));

        var high = await _service.CreateTaskAsync(
            new CreateTaskRequest(
                "Fix login",
                laneA.Id,
                Description: "auth bug",
                Priority: TaskPriority.High,
                Tags: ["urgent", "ui"],
                AssigneeId: "user_1",
                DueDate: new DateTimeOffset(2026, 1, 10, 0, 0, 0, TimeSpan.Zero)
            )
        );
        var docs = await _service.CreateTaskAsync(
            new CreateTaskRequest(
                "Write docs",
                laneA.Id,
                Description: "api docs",
                Priority: TaskPriority.Low,
                Tags: ["backend"],
                AssigneeId: "user_2",
                DueDate: new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero)
            )
        );
        var other = await _service.CreateTaskAsync(
            new CreateTaskRequest(
                "Other",
                laneB.Id,
                Priority: TaskPriority.Medium,
                Tags: ["urgent"],
                AssigneeId: "user_1"
            )
        );
        await _service.CreateTaskAsync(
            new CreateTaskRequest(
                "Substring tag",
                laneB.Id,
                Tags: ["not-urgent"],
                AssigneeId: "user_2"
            )
        );

        async Task<string[]> QueryIds(KanbanTaskQuery query) =>
            (await _service.GetTasksAsync(query)).Select(task => task.Id).ToArray();

        Assert.Equal([high.Id, docs.Id], await QueryIds(new KanbanTaskQuery(LaneId: laneA.Id)));
        Assert.Equal([high.Id], await QueryIds(new KanbanTaskQuery(Priority: TaskPriority.High)));
        Assert.Equal(
            [high.Id, other.Id],
            await QueryIds(new KanbanTaskQuery(AssigneeId: "user_1"))
        );
        Assert.Equal([high.Id, other.Id], await QueryIds(new KanbanTaskQuery(Tag: "urgent")));
        Assert.Equal(
            [docs.Id],
            await QueryIds(
                new KanbanTaskQuery(
                    DueAfter: new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero)
                )
            )
        );
        Assert.Equal(
            [high.Id],
            await QueryIds(
                new KanbanTaskQuery(
                    DueBefore: new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero)
                )
            )
        );
        Assert.Equal([high.Id], await QueryIds(new KanbanTaskQuery(Search: "login")));
        Assert.Equal([high.Id], await QueryIds(new KanbanTaskQuery(Search: "auth")));
        Assert.Equal([docs.Id], await QueryIds(new KanbanTaskQuery(Search: "docs")));

        var expanded = await _service.GetTasksAsync(
            new KanbanTaskQuery(LaneId: laneA.Id, Expand: "lane")
        );
        Assert.Equal([high.Id, docs.Id], expanded.Select(task => task.Id));
        Assert.All(expanded, task => Assert.NotNull(task.Record));
        Assert.Equal("Lane A", expanded[0].Record!.Get("expand.lane.title", string.Empty));
    }

    [Fact]
    public async Task GetBoardAsync_combines_lanes_and_filtered_tasks()
    {
        var first = await _service.CreateLaneAsync(new CreateLaneRequest("First"));
        var second = await _service.CreateLaneAsync(new CreateLaneRequest("Second"));
        var task = await _service.CreateTaskAsync(new CreateTaskRequest("Task", first.Id));
        await _service.CreateTaskAsync(new CreateTaskRequest("Other", second.Id));

        var board = await _service.GetBoardAsync(new KanbanTaskQuery(LaneId: first.Id));

        Assert.Equal([first.Id, second.Id], board.Lanes.Select(lane => lane.Id));
        Assert.Equal([task.Id], board.Tasks.Select(item => item.Id));
        Assert.All(board.Lanes, lane => Assert.NotNull(lane.Record));
        Assert.All(board.Tasks, item => Assert.NotNull(item.Record));
    }

    [Fact]
    public async Task MoveTaskAsync_reorders_within_lane_and_clamps_order()
    {
        var lane = await _service.CreateLaneAsync(new CreateLaneRequest("Lane"));
        var first = await _service.CreateTaskAsync(new CreateTaskRequest("First", lane.Id));
        var second = await _service.CreateTaskAsync(new CreateTaskRequest("Second", lane.Id));
        var third = await _service.CreateTaskAsync(new CreateTaskRequest("Third", lane.Id));

        var moved = await _service.MoveTaskAsync(first.Id, lane.Id, newOrder: 99);
        Assert.Equal(2, moved.Order);
        Assert.Equal(lane.Id, moved.LaneId);

        var afterMove = await _service.GetTasksAsync(new KanbanTaskQuery(LaneId: lane.Id));
        Assert.Equal([second.Id, third.Id, first.Id], afterMove.Select(task => task.Id));
        Assert.Equal([0, 1, 2], afterMove.Select(task => task.Order));

        var movedToStart = await _service.MoveTaskAsync(third.Id, lane.Id, newOrder: -5);
        Assert.Equal(0, movedToStart.Order);

        var afterSecondMove = await _service.GetTasksAsync(new KanbanTaskQuery(LaneId: lane.Id));
        Assert.Equal([third.Id, second.Id, first.Id], afterSecondMove.Select(task => task.Id));
        Assert.Equal([0, 1, 2], afterSecondMove.Select(task => task.Order));
    }

    [Fact]
    public async Task MoveTaskAsync_cross_lane_updates_lane_and_compacts_orders()
    {
        var source = await _service.CreateLaneAsync(new CreateLaneRequest("Source"));
        var target = await _service.CreateLaneAsync(new CreateLaneRequest("Target"));
        var s1 = await _service.CreateTaskAsync(new CreateTaskRequest("S1", source.Id));
        var s2 = await _service.CreateTaskAsync(new CreateTaskRequest("S2", source.Id));
        var s3 = await _service.CreateTaskAsync(new CreateTaskRequest("S3", source.Id));
        var t1 = await _service.CreateTaskAsync(new CreateTaskRequest("T1", target.Id));
        var t2 = await _service.CreateTaskAsync(new CreateTaskRequest("T2", target.Id));

        var moved = await _service.MoveTaskAsync(s1.Id, target.Id, newOrder: 1);

        Assert.Equal(target.Id, moved.LaneId);
        Assert.Equal(1, moved.Order);

        var sourceTasks = await _service.GetTasksAsync(new KanbanTaskQuery(LaneId: source.Id));
        Assert.Equal([s2.Id, s3.Id], sourceTasks.Select(task => task.Id));
        Assert.Equal([0, 1], sourceTasks.Select(task => task.Order));

        var targetTasks = await _service.GetTasksAsync(new KanbanTaskQuery(LaneId: target.Id));
        Assert.Equal([t1.Id, s1.Id, t2.Id], targetTasks.Select(task => task.Id));
        Assert.Equal([0, 1, 2], targetTasks.Select(task => task.Order));

        var movedToEnd = await _service.MoveTaskAsync(s2.Id, target.Id, newOrder: 99);
        Assert.Equal(3, movedToEnd.Order);

        sourceTasks = await _service.GetTasksAsync(new KanbanTaskQuery(LaneId: source.Id));
        Assert.Equal([s3.Id], sourceTasks.Select(task => task.Id));
        Assert.Equal([0], sourceTasks.Select(task => task.Order));

        targetTasks = await _service.GetTasksAsync(new KanbanTaskQuery(LaneId: target.Id));
        Assert.Equal([t1.Id, s1.Id, t2.Id, s2.Id], targetTasks.Select(task => task.Id));
        Assert.Equal([0, 1, 2, 3], targetTasks.Select(task => task.Order));
    }

    [Fact]
    public async Task DeleteTaskAsync_removes_the_task()
    {
        var lane = await _service.CreateLaneAsync(new CreateLaneRequest("Lane"));
        var task = await _service.CreateTaskAsync(new CreateTaskRequest("Task", lane.Id));

        await _service.DeleteTaskAsync(task.Id);

        Assert.Empty(await _service.GetTasksAsync());
        await Assert.ThrowsAsync<PocketBaseException>(() => _service.GetTaskAsync(task.Id));
    }

    [Fact]
    public async Task Attachments_upload_append_replace_remove_and_build_urls()
    {
        var lane = await _service.CreateLaneAsync(new CreateLaneRequest("Lane"));
        var task = await _service.CreateTaskAsync(
            new CreateTaskRequest("Files", lane.Id),
            [FileUpload.FromBytes(Encoding.UTF8.GetBytes("initial"), "initial.txt", "text/plain")]
        );

        Assert.Single(task.Attachments);
        var initialName = task.Attachments[0];
        Assert.False(string.IsNullOrWhiteSpace(initialName));

        var appended = await _service.UploadTaskAttachmentsAsync(
            task.Id,
            [FileUpload.FromBytes(Encoding.UTF8.GetBytes("second"), "second.txt", "text/plain")]
        );

        Assert.Equal(2, appended.Attachments.Count);
        Assert.Contains(initialName, appended.Attachments);
        var secondName = appended.Attachments.Single(name => name != initialName);

        var removed = await _service.RemoveTaskAttachmentsAsync(task.Id, [initialName]);
        Assert.Equal([secondName], removed.Attachments);

        var replaced = await _service.ReplaceTaskAttachmentsAsync(
            task.Id,
            [FileUpload.FromBytes(Encoding.UTF8.GetBytes("third"), "third.txt", "text/plain")]
        );

        Assert.Single(replaced.Attachments);
        Assert.DoesNotContain(secondName, replaced.Attachments);
        var thirdName = replaced.Attachments[0];

        var fetched = await _service.GetTaskAsync(task.Id);
        Assert.Equal([thirdName], fetched.Attachments);

        var url = await _service.GetAttachmentUrlAsync(task.Id, thirdName, thumb: "100x100");
        Assert.StartsWith($"{_fixture.BaseUrl}/api/files/", url);
        Assert.Contains(task.Id, url);
        Assert.Contains("thumb=100x100", url);

        var direct = _service.GetAttachmentUrl(
            replaced.Record!,
            thirdName,
            thumb: "20x20",
            token: "direct-token"
        );
        Assert.Contains("thumb=20x20", direct);
        Assert.Contains("token=direct-token", direct);

        var protectedUrl = await _service.GetAttachmentUrlAsync(
            task.Id,
            thirdName,
            useProtectedToken: true
        );
        Assert.Contains("token=", protectedUrl);
    }

    [Fact]
    public async Task SubscribeToTasksAsync_receives_create_and_update_events()
    {
        var lane = await _service.CreateLaneAsync(new CreateLaneRequest("Lane"));
        var channel = Channel.CreateUnbounded<(string Action, RecordModel? Record)>();
        var unsubscribe = await _service.SubscribeToTasksAsync(
            (action, record) => channel.Writer.TryWrite((action, record))
        );

        try
        {
            var created = await _service.CreateTaskAsync(
                new CreateTaskRequest("Realtime", lane.Id)
            );
            var createEvent = await channel
                .Reader.ReadAsync()
                .AsTask()
                .WaitAsync(TimeSpan.FromSeconds(10));

            Assert.Equal("create", createEvent.Action);
            Assert.NotNull(createEvent.Record);
            Assert.Equal(created.Id, createEvent.Record!.Id);
            Assert.Equal("Realtime", createEvent.Record.Get("title", string.Empty));

            await _service.UpdateTaskAsync(
                created.Id,
                new UpdateTaskRequest(Title: "Realtime updated")
            );
            var updateEvent = await channel
                .Reader.ReadAsync()
                .AsTask()
                .WaitAsync(TimeSpan.FromSeconds(10));

            Assert.Equal("update", updateEvent.Action);
            Assert.NotNull(updateEvent.Record);
            Assert.Equal(created.Id, updateEvent.Record!.Id);
            Assert.Equal("Realtime updated", updateEvent.Record.Get("title", string.Empty));
        }
        finally
        {
            await unsubscribe();
        }
    }
}
