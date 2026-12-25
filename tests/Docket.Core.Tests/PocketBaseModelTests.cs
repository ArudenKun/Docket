using System.Text.Json;
using System.Text.Json.Serialization;
using Docket.Core.Kanban;
using Docket.Core.PocketBase.Models;
using PocketBase.SDK.Abstractions;

namespace Docket.Core.Tests;

public class PocketBaseModelTests
{
    private sealed class TestModel : PocketBaseModel
    {
        [JsonPropertyName("title")]
        public string Title { get; init; } = string.Empty;

        [JsonPropertyName("count")]
        public int Count { get; init; }
    }

    private static RecordModel CreateRecord(string json)
    {
        using var document = JsonDocument.Parse(json);
        return RecordModel.FromJson(document.RootElement.Clone());
    }

    [Fact]
    public void ToModel_deserializes_fields_and_keeps_same_record_reference()
    {
        var record = CreateRecord(
            """
            {
              "id": "rec_1",
              "collectionId": "col_1",
              "collectionName": "items",
              "created": "2026-01-02T03:04:05.000Z",
              "updated": "2026-01-03T04:05:06.000Z",
              "title": "Hello",
              "count": 7
            }
            """
        );

        var model = record.ToModel<TestModel>();

        Assert.Same(record, model.Record);
        Assert.Equal("rec_1", model.Id);
        Assert.Equal("col_1", model.CollectionId);
        Assert.Equal("items", model.CollectionName);
        Assert.Equal(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero), model.Created);
        Assert.Equal(new DateTimeOffset(2026, 1, 3, 4, 5, 6, TimeSpan.Zero), model.Updated);
        Assert.Equal("Hello", model.Title);
        Assert.Equal(7, model.Count);
    }

    [Fact]
    public void ToModel_rejects_null_record()
    {
        Assert.Throws<ArgumentNullException>(() => ((RecordModel)null!).ToModel<TestModel>());
    }

    [Fact]
    public void Minimal_record_uses_defaults_and_parses_pocketbase_dates()
    {
        var record = CreateRecord(
            """
            {
              "id": "rec_min",
              "created": "2026-02-03 04:05:06.789Z",
              "updated": "2026-02-04 05:06:07.000Z"
            }
            """
        );

        var model = record.ToModel<TestModel>();

        Assert.Same(record, model.Record);
        Assert.Equal("rec_min", model.Id);
        Assert.Equal(string.Empty, model.CollectionId);
        Assert.Equal(string.Empty, model.CollectionName);
        Assert.Equal(new DateTimeOffset(2026, 2, 3, 4, 5, 6, 789, TimeSpan.Zero), model.Created);
        Assert.Equal(new DateTimeOffset(2026, 2, 4, 5, 6, 7, TimeSpan.Zero), model.Updated);
        Assert.Equal(string.Empty, model.Title);
        Assert.Equal(0, model.Count);
    }

    [Fact]
    public void KanbanLane_maps_fields_and_treats_zero_wip_limit_as_unset()
    {
        var limitedRecord = CreateRecord(
            """
            {
              "id": "lane_1",
              "collectionId": "lanes_col",
              "collectionName": "lanes",
              "title": "Todo",
              "order": 2,
              "color": "#112233",
              "wip_limit": 5,
              "created": "2026-01-02 03:04:05.000Z",
              "updated": "2026-01-03 04:05:06.000Z"
            }
            """
        );

        var limited = limitedRecord.ToModel<KanbanLane>();

        Assert.Same(limitedRecord, limited.Record);
        Assert.Equal("Todo", limited.Title);
        Assert.Equal(2, limited.Order);
        Assert.Equal("#112233", limited.Color);
        Assert.Equal(5, limited.WipLimit);

        var unlimited = CreateRecord(
                """
                {
                  "id": "lane_2",
                  "collectionName": "lanes",
                  "title": "Done",
                  "wip_limit": 0
                }
                """
            )
            .ToModel<KanbanLane>();

        Assert.Null(unlimited.WipLimit);
        Assert.Equal("Done", unlimited.Title);
    }

    [Fact]
    public void KanbanTask_maps_fields_and_handles_unset_json_and_dates()
    {
        var record = CreateRecord(
            """
            {
              "id": "task_1",
              "collectionId": "tasks_col",
              "collectionName": "tasks",
              "title": "Fix bug",
              "description": "Details",
              "lane": "lane_1",
              "order": 3,
              "priority": "high",
              "tags": ["bug", "ui"],
              "assignee": "user_1",
              "due_date": "2026-04-05 06:07:08.500Z",
              "attachments": ["a.png"],
              "created": "2026-01-02 03:04:05.000Z",
              "updated": "2026-01-03 04:05:06.000Z"
            }
            """
        );

        var task = record.ToModel<KanbanTask>();

        Assert.Same(record, task.Record);
        Assert.Equal("Fix bug", task.Title);
        Assert.Equal("Details", task.Description);
        Assert.Equal("lane_1", task.LaneId);
        Assert.Equal(3, task.Order);
        Assert.Equal(TaskPriority.High, task.Priority);
        Assert.Equal(["bug", "ui"], task.Tags);
        Assert.Equal("user_1", task.AssigneeId);
        Assert.Equal(new DateTimeOffset(2026, 4, 5, 6, 7, 8, 500, TimeSpan.Zero), task.DueDate);
        Assert.Equal(["a.png"], task.Attachments);

        var unset = CreateRecord(
                """
                {
                  "id": "task_2",
                  "collectionName": "tasks",
                  "title": "Minimal",
                  "due_date": "",
                  "tags": null
                }
                """
            )
            .ToModel<KanbanTask>();

        Assert.Equal("task_2", unset.Id);
        Assert.Equal("Minimal", unset.Title);
        Assert.Null(unset.DueDate);
        Assert.Empty(unset.Tags);
        Assert.Empty(unset.Attachments);
        Assert.Equal(TaskPriority.Medium, unset.Priority);
    }

    [Fact]
    public void Get_reads_raw_record_fields_and_dot_paths()
    {
        var record = CreateRecord(
            """
            {
              "id": "rec_1",
              "title": "Hello",
              "unmapped": "raw",
              "nested": { "name": "Inner" }
            }
            """
        );

        var model = record.ToModel<TestModel>();

        Assert.Equal("raw", model.Get("unmapped", string.Empty));
        Assert.Equal("Inner", model.Get("nested.name", string.Empty));
        Assert.Equal("fallback", model.Get("missing", "fallback"));
    }

    [Fact]
    public void Get_without_record_throws()
    {
        var model = new TestModel { Title = "Manual" };

        Assert.Null(model.Record);
        Assert.Throws<InvalidOperationException>(() => model.Get("title", string.Empty));
    }

    [Fact]
    public void Model_without_record_deserialization_has_no_record()
    {
        var model = JsonSerializer.Deserialize<TestModel>("""{"id":"rec_1","title":"Hello"}""");

        Assert.NotNull(model);
        Assert.Null(model.Record);
        Assert.Equal("rec_1", model.Id);
    }

    [Fact]
    public void Serialization_ignores_record_reference()
    {
        var record = CreateRecord(
            """{"id":"rec_1","collectionId":"col_1","collectionName":"items","title":"Hello"}"""
        );
        var model = record.ToModel<TestModel>();

        var json = JsonSerializer.Serialize(model);

        using var document = JsonDocument.Parse(json);
        Assert.False(document.RootElement.TryGetProperty("record", out _));
        Assert.False(document.RootElement.TryGetProperty("Record", out _));
        Assert.Equal("rec_1", document.RootElement.GetProperty("id").GetString());
    }

    [Fact]
    public void PocketBaseUser_maps_from_auth_record()
    {
        var record = CreateRecord(
            """
            {
              "id": "user_1",
              "collectionId": "users_collection_id",
              "collectionName": "users",
              "email": "jane@example.com",
              "name": "Jane",
              "avatar": "avatar.png"
            }
            """
        );

        var user = record.ToModel<PocketBaseUser>();

        Assert.Same(record, user.Record);
        Assert.Equal("user_1", user.Id);
        Assert.Equal("jane@example.com", user.Email);
        Assert.Equal("Jane", user.Name);
        Assert.Equal("avatar.png", user.Avatar);
    }
}
