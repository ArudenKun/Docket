using System.Text.Json;
using Docket.Core.Kanban;
using Docket.Core.Tests.Support;
using PocketBase.SDK;
using PocketBase.SDK.Abstractions;

namespace Docket.Core.Tests;

public class KanbanServiceTests
{
    private const string LanesPath = "/api/collections/lanes/records";
    private const string TasksPath = "/api/collections/tasks/records";

    private static (KanbanService Service, FakePocketBaseTransport Transport) CreateService(
        Func<CapturedRequest, JsonElement> handler
    )
    {
        var transport = new FakePocketBaseTransport { Handler = handler };
        var client = new PocketBaseClient(
            transport,
            new PocketBaseOptions { BaseUrl = "http://localhost" }
        );
        return (new KanbanService(client), transport);
    }

    private static Dictionary<string, object?> Lane(
        string id,
        int order,
        string title = "Lane",
        string? color = null,
        int? wipLimit = null
    ) =>
        new()
        {
            ["id"] = id,
            ["collectionId"] = "lanes_col",
            ["collectionName"] = "lanes",
            ["title"] = title,
            ["order"] = order,
            ["color"] = color,
            ["wip_limit"] = wipLimit,
            ["created"] = "2026-01-01T00:00:00.000Z",
            ["updated"] = "2026-01-01T00:00:00.000Z",
        };

    private static Dictionary<string, object?> Task(
        string id,
        string laneId,
        int order,
        string title = "Task"
    ) =>
        new()
        {
            ["id"] = id,
            ["collectionId"] = "tasks_col",
            ["collectionName"] = "tasks",
            ["title"] = title,
            ["description"] = null,
            ["lane"] = laneId,
            ["order"] = order,
            ["priority"] = TaskPriority.Medium,
            ["tags"] = Array.Empty<string>(),
            ["assignee"] = null,
            ["due_date"] = null,
            ["attachments"] = Array.Empty<string>(),
            ["created"] = "2026-01-01T00:00:00.000Z",
            ["updated"] = "2026-01-01T00:00:00.000Z",
        };

    [Fact]
    public async Task GetLanesAsync_requests_sorted_pages_and_maps_records()
    {
        var (service, transport) = CreateService(request =>
        {
            Assert.Equal("GET", request.Method);
            Assert.Equal(LanesPath, request.Path);
            Assert.Equal("order,created", request.QueryValue("sort"));
            Assert.Equal("200", request.QueryValue("perPage"));

            return request.QueryValue("page") switch
            {
                "1" => FakePocketBaseTransport.List(
                    [Lane("lane_1", 0)],
                    page: 1,
                    perPage: 200,
                    totalItems: 2,
                    totalPages: 2
                ),
                "2" => FakePocketBaseTransport.List(
                    [Lane("lane_2", 1)],
                    page: 2,
                    perPage: 200,
                    totalItems: 2,
                    totalPages: 2
                ),
                _ => throw new InvalidOperationException("Unexpected page."),
            };
        });

        var lanes = await service.GetLanesAsync();

        Assert.Collection(
            lanes,
            lane =>
            {
                Assert.Equal("lane_1", lane.Id);
                Assert.Equal("lanes_col", lane.CollectionId);
                Assert.NotNull(lane.Record);
                Assert.Equal("lane_1", lane.Record.Data["id"]?.ToString());
            },
            lane => Assert.Equal("lane_2", lane.Id)
        );
        Assert.Equal(2, transport.Requests.Count);
    }

    [Fact]
    public async Task GetLaneAsync_maps_record_and_validates_id()
    {
        var (service, transport) = CreateService(request =>
        {
            Assert.Equal($"{LanesPath}/lane%201", request.Path);
            return FakePocketBaseTransport.Json(Lane("lane 1", 3, "Work", "#fff", 5));
        });

        var lane = await service.GetLaneAsync("lane 1");

        Assert.Equal("lane 1", lane.Id);
        Assert.Equal("Work", lane.Title);
        Assert.Equal(3, lane.Order);
        Assert.Equal("#fff", lane.Color);
        Assert.Equal(5, lane.WipLimit);
        Assert.NotNull(lane.Record);
        Assert.Equal("lanes", lane.Record!.CollectionName);
        Assert.NotEmpty(transport.Requests);

        await Assert.ThrowsAsync<ArgumentException>(() => service.GetLaneAsync(" "));
    }

    [Fact]
    public async Task CreateLaneAsync_uses_next_order_and_expected_body()
    {
        var (service, transport) = CreateService(request =>
        {
            if (request.Method == "GET")
            {
                Assert.Equal(LanesPath, request.Path);
                Assert.Equal("-order", request.QueryValue("sort"));
                Assert.Equal("1", request.QueryValue("perPage"));
                return FakePocketBaseTransport.List([Lane("lane_max", 4)], page: 1, perPage: 1);
            }

            Assert.Equal("POST", request.Method);
            Assert.Equal(LanesPath, request.Path);

            var body = request.BodyAsDictionary();
            Assert.Equal("New lane", body["title"]);
            Assert.Equal(5, body["order"]);
            Assert.Equal("#abc", body["color"]);
            Assert.Equal(3, body["wip_limit"]);

            return FakePocketBaseTransport.Json(Lane("lane_new", 5, "New lane", "#abc", 3));
        });

        var lane = await service.CreateLaneAsync(
            new CreateLaneRequest("  New lane  ", Color: "#abc", WipLimit: 3)
        );

        Assert.Equal("lane_new", lane.Id);
        Assert.Equal(5, lane.Order);
        Assert.NotNull(lane.Record);
        Assert.Equal(2, transport.Requests.Count);
    }

    [Fact]
    public async Task CreateLaneAsync_with_explicit_order_skips_lookup_and_defaults_to_zero_when_empty()
    {
        var (service, transport) = CreateService(request =>
        {
            if (request.Method == "GET")
                return FakePocketBaseTransport.EmptyList(page: 1, perPage: 1);

            Assert.Equal("POST", request.Method);
            var body = request.BodyAsDictionary();
            Assert.Equal(0, body["order"]);
            Assert.Null(body["color"]);
            Assert.Null(body["wip_limit"]);
            return FakePocketBaseTransport.Json(Lane("lane_new", 0, "Lane"));
        });

        await service.CreateLaneAsync(new CreateLaneRequest("Lane"));
        Assert.Equal(2, transport.Requests.Count);
        Assert.Equal("GET", transport.Requests[0].Method);

        var (service2, transport2) = CreateService(request =>
        {
            Assert.Equal("POST", request.Method);
            Assert.Equal(9, request.BodyAsDictionary()["order"]);
            return FakePocketBaseTransport.Json(Lane("lane_new", 9, "Lane"));
        });

        await service2.CreateLaneAsync(new CreateLaneRequest("Lane", Order: 9));
        Assert.Single(transport2.Requests);
    }

    [Fact]
    public async Task UpdateLaneAsync_sends_only_provided_fields_and_clear_wip_limit()
    {
        var (service, transport) = CreateService(request =>
        {
            Assert.Equal("PATCH", request.Method);
            Assert.Equal($"{LanesPath}/lane_1", request.Path);

            var body = request.BodyAsDictionary();
            Assert.Equal(["title", "order", "wip_limit"], body.Keys.ToArray());
            Assert.Equal("Renamed", body["title"]);
            Assert.Equal(2, body["order"]);
            Assert.Null(body["wip_limit"]);

            return FakePocketBaseTransport.Json(Lane("lane_1", 2, "Renamed"));
        });

        var lane = await service.UpdateLaneAsync(
            "lane_1",
            new UpdateLaneRequest(Title: " Renamed ", Order: 2, WipLimit: 7, ClearWipLimit: true)
        );

        Assert.Equal("Renamed", lane.Title);
        Assert.Single(transport.Requests);
    }

    [Fact]
    public async Task UpdateLaneAsync_empty_request_gets_current_lane_without_patch()
    {
        var (service, transport) = CreateService(request =>
        {
            Assert.Equal("GET", request.Method);
            Assert.Equal($"{LanesPath}/lane_1", request.Path);
            return FakePocketBaseTransport.Json(Lane("lane_1", 0));
        });

        var lane = await service.UpdateLaneAsync("lane_1", new UpdateLaneRequest());

        Assert.Equal("lane_1", lane.Id);
        Assert.Single(transport.Requests);
    }

    [Fact]
    public async Task ReorderLanesAsync_validates_and_skips_unchanged_orders()
    {
        var (service, transport) = CreateService(request =>
        {
            Assert.Equal("GET", request.Method);
            return FakePocketBaseTransport.List([Lane("a", 0), Lane("b", 1)], totalPages: 1);
        });

        await service.ReorderLanesAsync([]);
        Assert.Empty(transport.Requests);

        await service.ReorderLanesAsync(["a", "b"]);
        Assert.Single(transport.Requests);

        await Assert.ThrowsAsync<ArgumentException>(() => service.ReorderLanesAsync(["a", "a"]));
        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            service.ReorderLanesAsync(["missing"])
        );
    }

    [Fact]
    public async Task ReorderLanesAsync_sends_batch_updates_for_changed_lanes()
    {
        var (service, transport) = CreateService(request =>
        {
            if (request.Method == "GET")
                return FakePocketBaseTransport.List([Lane("a", 0), Lane("b", 1), Lane("c", 2)]);

            Assert.Equal("POST", request.Method);
            Assert.Equal("/api/batch", request.Path);

            var requests = request.BatchRequests();
            Assert.Equal(3, requests.Count);
            Assert.Equal("PATCH", requests[0].GetProperty("method").GetString());
            Assert.Equal($"{LanesPath}/b", requests[0].GetProperty("url").GetString());
            Assert.Equal(0, requests[0].GetProperty("body").GetProperty("order").GetInt32());
            Assert.Equal($"{LanesPath}/c", requests[1].GetProperty("url").GetString());
            Assert.Equal(1, requests[1].GetProperty("body").GetProperty("order").GetInt32());
            Assert.Equal($"{LanesPath}/a", requests[2].GetProperty("url").GetString());
            Assert.Equal(2, requests[2].GetProperty("body").GetProperty("order").GetInt32());
            return FakePocketBaseTransport.BatchResponse();
        });

        await service.ReorderLanesAsync(["b", "c", "a"]);

        Assert.Equal(2, transport.Requests.Count);
        Assert.Equal("/api/batch", transport.Requests[1].Path);
    }

    [Fact]
    public async Task DeleteLaneAsync_without_target_deletes_collection_record()
    {
        var (service, transport) = CreateService(request =>
        {
            Assert.Equal("DELETE", request.Method);
            Assert.Equal($"{LanesPath}/lane_1", request.Path);
            return FakePocketBaseTransport.Json(null);
        });

        await service.DeleteLaneAsync("lane_1");

        Assert.Single(transport.Requests);
        await Assert.ThrowsAsync<ArgumentException>(() => service.DeleteLaneAsync(" "));
    }

    [Fact]
    public async Task DeleteLaneAsync_rejects_same_migration_target()
    {
        var (service, transport) = CreateService(_ => throw new InvalidOperationException());

        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.DeleteLaneAsync("lane_1", moveTasksToLaneId: "lane_1")
        );
        Assert.Empty(transport.Requests);
    }

    [Fact]
    public async Task DeleteLaneAsync_migrates_tasks_in_batch_then_deletes_lane()
    {
        var (service, transport) = CreateService(request =>
        {
            if (request.Method == "GET" && request.Path == $"{LanesPath}/target")
                return FakePocketBaseTransport.Json(Lane("target", 1));

            if (request.Method == "GET" && request.Path == TasksPath)
            {
                if (request.QueryValue("filter") == "lane = 'source'")
                {
                    Assert.Equal("order,created", request.QueryValue("sort"));
                    return FakePocketBaseTransport.List([
                        Task("t1", "source", 0),
                        Task("t2", "source", 1),
                    ]);
                }

                Assert.Equal("lane = 'target'", request.QueryValue("filter"));
                Assert.Equal("-order", request.QueryValue("sort"));
                Assert.Equal("1", request.QueryValue("perPage"));
                return FakePocketBaseTransport.List(
                    [Task("existing", "target", 4)],
                    page: 1,
                    perPage: 1
                );
            }

            Assert.Equal("POST", request.Method);
            Assert.Equal("/api/batch", request.Path);
            var requests = request.BatchRequests();
            Assert.Equal(3, requests.Count);
            Assert.Equal($"{TasksPath}/t1", requests[0].GetProperty("url").GetString());
            Assert.Equal("target", requests[0].GetProperty("body").GetProperty("lane").GetString());
            Assert.Equal(5, requests[0].GetProperty("body").GetProperty("order").GetInt32());
            Assert.Equal($"{TasksPath}/t2", requests[1].GetProperty("url").GetString());
            Assert.Equal(6, requests[1].GetProperty("body").GetProperty("order").GetInt32());
            Assert.Equal("DELETE", requests[2].GetProperty("method").GetString());
            Assert.Equal($"{LanesPath}/source", requests[2].GetProperty("url").GetString());
            return FakePocketBaseTransport.BatchResponse();
        });

        await service.DeleteLaneAsync("source", moveTasksToLaneId: "target");

        Assert.Equal(4, transport.Requests.Count);
    }

    [Fact]
    public async Task GetTasksAsync_builds_filter_sort_and_expand()
    {
        var query = new KanbanTaskQuery(
            LaneId: "lane_1",
            Search: "  fix bug  ",
            Priority: TaskPriority.High,
            AssigneeId: "user_1",
            Tag: "urgent",
            DueAfter: new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero),
            DueBefore: new DateTimeOffset(2026, 2, 3, 4, 5, 6, TimeSpan.Zero),
            Expand: "lane"
        );

        var (service, transport) = CreateService(request =>
        {
            Assert.Equal("GET", request.Method);
            Assert.Equal(TasksPath, request.Path);
            Assert.Equal("order,created", request.QueryValue("sort"));
            Assert.Equal("lane", request.QueryValue("expand"));
            Assert.Equal(
                "lane = 'lane_1' && priority = 'high' && assignee = 'user_1' && tags ?~ '\"urgent\"' && due_date != '' && due_date >= '2026-01-02 03:04:05.000Z' && due_date <= '2026-02-03 04:05:06.000Z' && (title ~ 'fix bug' || description ~ 'fix bug')",
                request.QueryValue("filter")
            );
            return FakePocketBaseTransport.List([Task("t1", "lane_1", 0)]);
        });

        var tasks = await service.GetTasksAsync(query);

        Assert.Single(tasks);
        Assert.Equal("t1", tasks[0].Id);
        Assert.Single(transport.Requests);
    }

    [Fact]
    public async Task GetTasksAsync_omits_blank_and_null_query_filters()
    {
        var (service, transport) = CreateService(request =>
        {
            Assert.Null(request.QueryValue("filter"));
            Assert.Null(request.QueryValue("expand"));
            return FakePocketBaseTransport.EmptyList();
        });

        await service.GetTasksAsync();
        await service.GetTasksAsync(new KanbanTaskQuery(LaneId: " ", Priority: " ", Search: " "));
        await service.GetTasksAsync(null);

        Assert.Equal(3, transport.Requests.Count);
    }

    [Fact]
    public async Task GetTaskAsync_maps_record_and_validates_id()
    {
        var (service, _) = CreateService(request =>
        {
            Assert.Equal($"{TasksPath}/t1", request.Path);
            return FakePocketBaseTransport.Json(Task("t1", "lane_1", 2, "Title"));
        });

        var task = await service.GetTaskAsync("t1");

        Assert.Equal("t1", task.Id);
        Assert.Equal("lane_1", task.LaneId);
        Assert.Equal(2, task.Order);
        Assert.Equal("Title", task.Title);
        Assert.NotNull(task.Record);

        await Assert.ThrowsAsync<ArgumentException>(() => service.GetTaskAsync(" "));
    }

    [Fact]
    public async Task CreateTaskAsync_auto_orders_and_sends_all_provided_fields()
    {
        var due = new DateTimeOffset(2026, 3, 4, 5, 6, 7, TimeSpan.FromHours(2));
        var attachments = new[] { FileUpload.FromBytes([1, 2], "a.png") };

        var (service, transport) = CreateService(request =>
        {
            if (request.Method == "GET")
            {
                Assert.Equal(TasksPath, request.Path);
                Assert.Equal("lane = 'lane_1'", request.QueryValue("filter"));
                Assert.Equal("-order", request.QueryValue("sort"));
                return FakePocketBaseTransport.List(
                    [Task("existing", "lane_1", 7)],
                    page: 1,
                    perPage: 1
                );
            }

            Assert.Equal("POST", request.Method);
            var body = request.BodyAsDictionary();
            Assert.Equal("Task title", body["title"]);
            Assert.Equal("lane_1", body["lane"]);
            Assert.Equal(8, body["order"]);
            Assert.Equal(TaskPriority.High, body["priority"]);
            Assert.Equal("Description", body["description"]);
            Assert.Equal(["bug", "ui"], Assert.IsAssignableFrom<IEnumerable<string>>(body["tags"]));
            Assert.Equal("user_2", body["assignee"]);
            Assert.Equal("2026-03-04T03:06:07.0000000+00:00", body["due_date"]);
            Assert.Same(attachments, body["attachments"]);
            return FakePocketBaseTransport.Json(Task("t_new", "lane_1", 8, "Task title"));
        });

        var task = await service.CreateTaskAsync(
            new CreateTaskRequest(
                Title: "  Task title  ",
                LaneId: "lane_1",
                Description: "Description",
                Priority: TaskPriority.High,
                Tags: ["bug", "ui"],
                AssigneeId: "user_2",
                DueDate: due
            ),
            attachments
        );

        Assert.Equal("t_new", task.Id);
        Assert.NotNull(task.Record);
        Assert.Equal(2, transport.Requests.Count);
    }

    [Fact]
    public async Task CreateTaskAsync_with_explicit_order_and_no_optionals_omits_optional_fields()
    {
        var (service, transport) = CreateService(request =>
        {
            Assert.Equal("POST", request.Method);
            var body = request.BodyAsDictionary();
            Assert.Equal(["title", "lane", "order", "priority"], body.Keys.ToArray());
            Assert.Equal(4, body["order"]);
            return FakePocketBaseTransport.Json(Task("t_new", "lane_1", 4));
        });

        await service.CreateTaskAsync(new CreateTaskRequest("Task", "lane_1", Order: 4));

        Assert.Single(transport.Requests);
    }

    [Fact]
    public async Task CreateTaskAsync_validates_request()
    {
        var (service, _) = CreateService(_ => throw new InvalidOperationException());

        await Assert.ThrowsAsync<ArgumentNullException>(() => service.CreateTaskAsync(null!));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.CreateTaskAsync(new CreateTaskRequest(" ", "lane_1"))
        );
        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.CreateTaskAsync(new CreateTaskRequest("Title", " "))
        );
    }

    [Fact]
    public async Task UpdateTaskAsync_partial_update_and_due_date_rules()
    {
        var due = new DateTimeOffset(2026, 5, 6, 7, 8, 9, TimeSpan.Zero);

        var (service, transport) = CreateService(request =>
        {
            Assert.Equal("PATCH", request.Method);
            Assert.Equal($"{TasksPath}/t1", request.Path);
            var body = request.BodyAsDictionary();
            Assert.Equal(
                [
                    "title",
                    "description",
                    "lane",
                    "order",
                    "priority",
                    "tags",
                    "assignee",
                    "due_date",
                ],
                body.Keys.ToArray()
            );
            Assert.Equal("Updated", body["title"]);
            Assert.Equal(2, body["order"]);
            Assert.Equal(["x"], Assert.IsAssignableFrom<IEnumerable<string>>(body["tags"]));
            Assert.Equal("2026-05-06T07:08:09.0000000+00:00", body["due_date"]);
            return FakePocketBaseTransport.Json(Task("t1", "lane_2", 2, "Updated"));
        });

        var task = await service.UpdateTaskAsync(
            "t1",
            new UpdateTaskRequest(
                Title: " Updated ",
                Description: "Desc",
                LaneId: "lane_2",
                Order: 2,
                Priority: TaskPriority.Urgent,
                Tags: ["x"],
                AssigneeId: "u1",
                DueDate: due
            )
        );

        Assert.Equal("Updated", task.Title);
        Assert.Single(transport.Requests);
    }

    [Fact]
    public async Task UpdateTaskAsync_clear_due_date_and_empty_update()
    {
        var (service, transport) = CreateService(request =>
        {
            if (request.Method == "GET")
                return FakePocketBaseTransport.Json(Task("t1", "lane_1", 0));

            Assert.Equal("PATCH", request.Method);
            var body = request.BodyAsDictionary();
            Assert.Single(body);
            Assert.True(body.ContainsKey("due_date"));
            Assert.Null(body["due_date"]);
            return FakePocketBaseTransport.Json(Task("t1", "lane_1", 0));
        });

        await service.UpdateTaskAsync(
            "t1",
            new UpdateTaskRequest(
                DueDate: new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
                ClearDueDate: true
            )
        );

        await service.UpdateTaskAsync("t1", new UpdateTaskRequest());
        Assert.Equal(2, transport.Requests.Count);
        Assert.Equal(["PATCH", "GET"], transport.Requests.Select(r => r.Method).ToArray());
    }

    [Fact]
    public async Task MoveTaskAsync_same_lane_reorders_and_clamps_position()
    {
        var (service, transport) = CreateService(request =>
        {
            if (request.Method == "GET" && request.Path == $"{TasksPath}/t2")
                return FakePocketBaseTransport.Json(Task("t2", "lane_1", 1));

            if (request.Method == "GET" && request.Path == TasksPath)
            {
                Assert.Equal("lane = 'lane_1'", request.QueryValue("filter"));
                return FakePocketBaseTransport.List([
                    Task("t1", "lane_1", 0),
                    Task("t2", "lane_1", 1),
                    Task("t3", "lane_1", 2),
                ]);
            }

            Assert.Equal("POST", request.Method);
            Assert.Equal("/api/batch", request.Path);
            var requests = request.BatchRequests();
            Assert.Equal(2, requests.Count);
            Assert.Equal($"{TasksPath}/t3", requests[0].GetProperty("url").GetString());
            Assert.Equal(1, requests[0].GetProperty("body").GetProperty("order").GetInt32());
            Assert.Equal($"{TasksPath}/t2", requests[1].GetProperty("url").GetString());
            Assert.Equal(2, requests[1].GetProperty("body").GetProperty("order").GetInt32());
            Assert.False(requests[1].GetProperty("body").TryGetProperty("lane", out _));
            return FakePocketBaseTransport.BatchResponse();
        });

        await service.MoveTaskAsync("t2", "lane_1", newOrder: 99);

        Assert.Equal(4, transport.Requests.Count);
        Assert.Equal("POST", transport.Requests[2].Method);
        Assert.Equal("GET", transport.Requests[3].Method);
    }

    [Fact]
    public async Task MoveTaskAsync_same_lane_unchanged_skips_batch()
    {
        var (service, transport) = CreateService(request =>
        {
            if (request.Method == "GET" && request.Path == $"{TasksPath}/t1")
                return FakePocketBaseTransport.Json(Task("t1", "lane_1", 0));

            return FakePocketBaseTransport.List([Task("t1", "lane_1", 0), Task("t2", "lane_1", 1)]);
        });

        var task = await service.MoveTaskAsync("t1", "lane_1", newOrder: 0);

        Assert.Equal("t1", task.Id);
        Assert.Equal(2, transport.Requests.Count);
        Assert.All(transport.Requests, request => Assert.Equal("GET", request.Method));
    }

    [Fact]
    public async Task MoveTaskAsync_cross_lane_updates_source_and_target_orders()
    {
        var (service, transport) = CreateService(request =>
        {
            if (request.Method == "GET" && request.Path == $"{TasksPath}/moving")
                return FakePocketBaseTransport.Json(Task("moving", "source", 0));

            if (request.Method == "GET" && request.Path == $"{LanesPath}/target")
                return FakePocketBaseTransport.Json(Lane("target", 1));

            if (request.Method == "GET" && request.Path == TasksPath)
            {
                return request.QueryValue("filter") switch
                {
                    "lane = 'source'" => FakePocketBaseTransport.List([
                        Task("moving", "source", 0),
                        Task("s2", "source", 1),
                    ]),
                    "lane = 'target'" => FakePocketBaseTransport.List([
                        Task("t1", "target", 0),
                        Task("t2", "target", 1),
                    ]),
                    var filter => throw new InvalidOperationException(
                        $"Unexpected filter: {filter}"
                    ),
                };
            }

            Assert.Equal("POST", request.Method);
            var requests = request.BatchRequests();
            Assert.Contains(requests, r =>
                r.GetProperty("url").GetString() == $"{TasksPath}/s2"
                && r.GetProperty("body").GetProperty("order").GetInt32() == 0
            );
            Assert.Contains(requests, r =>
                r.GetProperty("url").GetString() == $"{TasksPath}/moving"
                && r.GetProperty("body").GetProperty("lane").GetString() == "target"
                && r.GetProperty("body").GetProperty("order").GetInt32() == 1
            );
            Assert.Contains(requests, r =>
                r.GetProperty("url").GetString() == $"{TasksPath}/t2"
                && r.GetProperty("body").GetProperty("order").GetInt32() == 2
            );
            return FakePocketBaseTransport.BatchResponse();
        });

        await service.MoveTaskAsync("moving", "target", newOrder: 1);

        Assert.Equal(6, transport.Requests.Count);
    }

    [Fact]
    public async Task DeleteTaskAsync_validates_and_deletes()
    {
        var (service, transport) = CreateService(request =>
        {
            Assert.Equal("DELETE", request.Method);
            Assert.Equal($"{TasksPath}/t1", request.Path);
            return FakePocketBaseTransport.Json(null);
        });

        await service.DeleteTaskAsync("t1");
        Assert.Single(transport.Requests);
        await Assert.ThrowsAsync<ArgumentException>(() => service.DeleteTaskAsync(" "));
    }

    [Fact]
    public async Task Attachment_updates_use_expected_modifiers_and_skip_empty()
    {
        var (service, transport) = CreateService(request =>
        {
            if (request.Method == "GET")
                return FakePocketBaseTransport.Json(Task("t1", "lane_1", 0));

            Assert.Equal("PATCH", request.Method);
            var body = request.BodyAsDictionary();
            var key = body.Keys.Single();
            Assert.True(key is "attachments+" or "attachments" or "attachments-");
            return FakePocketBaseTransport.Json(Task("t1", "lane_1", 0));
        });

        var upload = FileUpload.FromBytes([1], "a.png");
        await service.UploadTaskAttachmentsAsync("t1", [upload]);
        await service.ReplaceTaskAttachmentsAsync("t1", [upload]);
        await service.RemoveTaskAttachmentsAsync("t1", ["a.png"]);

        Assert.Equal(3, transport.Requests.Count(r => r.Method == "PATCH"));

        var uploadKey = transport.Requests[0].BodyAsDictionary().Keys.Single();
        var replaceKey = transport.Requests[1].BodyAsDictionary().Keys.Single();
        var removeKey = transport.Requests[2].BodyAsDictionary().Keys.Single();
        Assert.Equal("attachments+", uploadKey);
        Assert.Equal("attachments", replaceKey);
        Assert.Equal("attachments-", removeKey);

        await service.UploadTaskAttachmentsAsync("t1", []);
        await service.ReplaceTaskAttachmentsAsync("t1", []);
        await service.RemoveTaskAttachmentsAsync("t1", []);

        Assert.Equal(2, transport.Requests.Count(r => r.Method == "GET"));
        Assert.Equal(4, transport.Requests.Count(r => r.Method == "PATCH"));
        Assert.Empty(
            Assert
                .IsAssignableFrom<System.Collections.IEnumerable>(
                    transport.Requests.Where(r => r.Method == "PATCH").Last().BodyAsDictionary()[
                        "attachments"
                    ]
                )
                .Cast<object>()
        );
    }

    [Fact]
    public async Task Attachment_urls_include_thumb_and_protected_token()
    {
        var (service, transport) = CreateService(request =>
        {
            if (request.Path == $"{TasksPath}/t1")
                return FakePocketBaseTransport.Json(Task("t1", "lane_1", 0));

            if (request.Path == "/api/files/token")
                return FakePocketBaseTransport.Json(new { token = "secret" });

            throw new InvalidOperationException(
                $"Unexpected request: {request.Method} {request.Path}"
            );
        });

        var url = await service.GetAttachmentUrlAsync("t1", "a.png", "100x100");
        Assert.Equal("http://localhost/api/files/tasks_col/t1/a.png?thumb=100x100", url);

        var protectedUrl = await service.GetAttachmentUrlAsync(
            "t1",
            "a.png",
            thumb: null,
            useProtectedToken: true
        );
        Assert.Equal("http://localhost/api/files/tasks_col/t1/a.png?token=secret", protectedUrl);
        Assert.Contains(transport.Requests, r => r.Path == "/api/files/token");

        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.GetAttachmentUrlAsync(" ", "a.png")
        );
        await Assert.ThrowsAsync<ArgumentException>(() => service.GetAttachmentUrlAsync("t1", " "));
        Assert.Throws<ArgumentNullException>(() => service.GetAttachmentUrl(null!, "a.png"));
        Assert.Throws<ArgumentException>(() => service.GetAttachmentUrl(Record("t1"), " "));
    }

    [Fact]
    public async Task Subscriptions_validate_arguments_before_connecting()
    {
        var (service, _) = CreateService(_ => throw new InvalidOperationException());

        await Assert.ThrowsAsync<ArgumentNullException>(() => service.SubscribeToLanesAsync(null!));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.SubscribeToLanesAsync((_, _) => { }, " ")
        );
        await Assert.ThrowsAsync<ArgumentNullException>(() => service.SubscribeToTasksAsync(null!));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.SubscribeToTasksAsync((_, _) => { }, " ")
        );
    }

    private static RecordModel Record(string id) =>
        RecordModel.FromJson(FakePocketBaseTransport.Json(Task(id, "lane_1", 0)).GetRawText());
}
