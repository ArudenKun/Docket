using System.Text.Json;
using System.Text.Json.Serialization;
using Docket.Core.PocketBase.Models;
using Docket.Core.PocketBase.Schema;

namespace Docket.Core.Tests;

public sealed class PocketBaseSchemaBuilderTests
{
    [Fact]
    public void DiscoverModels_finds_core_collections_and_metadata()
    {
        var schemas = PocketBaseSchemaBuilder.DiscoverModels(typeof(PocketBaseModel).Assembly);

        Assert.Equal(["lanes", "tasks", "users"], schemas.Select(schema => schema.Name));

        var lanes = Assert.Single(schemas, schema => schema.Name == "lanes");
        Assert.Equal(PocketBaseCollectionType.Base, lanes.Type);
        Assert.Equal(
            ["title", "user", "order", "color"],
            lanes.Fields.Select(field => field.Name)
        );

        var laneTitle = Assert.IsType<PocketBaseTextFieldSchema>(
            Assert.Single(lanes.Fields, field => field.Name == "title")
        );
        Assert.True(laneTitle.Required);
        Assert.Equal("text", laneTitle.WireType);

        var laneOrder = Assert.IsType<PocketBaseNumberFieldSchema>(
            Assert.Single(lanes.Fields, field => field.Name == "order")
        );
        Assert.True(laneOrder.OnlyInt);
        Assert.Null(laneOrder.Min);
        Assert.Null(laneOrder.Max);

        var laneUser = Assert.IsType<PocketBaseRelationFieldSchema>(
            Assert.Single(lanes.Fields, field => field.Name == "user")
        );
        Assert.Equal("users", laneUser.TargetCollection);
        Assert.True(laneUser.Required);

        var tasks = Assert.Single(schemas, schema => schema.Name == "tasks");
        Assert.Equal(
            [
                "title",
                "description",
                "lane",
                "order",
                "priority",
                "tags",
                "due_date",
                "attachments",
            ],
            tasks.Fields.Select(field => field.Name)
        );

        var laneRelation = Assert.IsType<PocketBaseRelationFieldSchema>(
            Assert.Single(tasks.Fields, field => field.Name == "lane")
        );
        Assert.Equal("lanes", laneRelation.TargetCollection);
        Assert.True(laneRelation.Required);
        Assert.Equal(1, laneRelation.MaxSelect);
        Assert.False(laneRelation.CascadeDelete);

        var tags = Assert.IsType<PocketBaseJsonFieldSchema>(
            Assert.Single(tasks.Fields, field => field.Name == "tags")
        );
        Assert.Equal(2000, tags.MaxSize);

        var dueDate = Assert.IsType<PocketBaseDateFieldSchema>(
            Assert.Single(tasks.Fields, field => field.Name == "due_date")
        );
        Assert.Null(dueDate.Min);
        Assert.Null(dueDate.Max);

        var attachments = Assert.IsType<PocketBaseFileFieldSchema>(
            Assert.Single(tasks.Fields, field => field.Name == "attachments")
        );
        Assert.Equal(10, attachments.MaxSelect);
        Assert.Equal(5 * 1024 * 1024, attachments.MaxSize);
        Assert.Empty(attachments.MimeTypes);
        Assert.Empty(attachments.Thumbs);
        Assert.False(attachments.Protected);

        using var attachmentJson = JsonDocument.Parse(attachments.ToJson().ToJsonString());
        var attachmentRoot = attachmentJson.RootElement;
        Assert.Equal("attachments", attachmentRoot.GetProperty("name").GetString());
        Assert.Equal("file", attachmentRoot.GetProperty("type").GetString());
        Assert.Equal(10, attachmentRoot.GetProperty("maxSelect").GetInt32());
        Assert.Equal(
            5 * 1024 * 1024,
            attachmentRoot.GetProperty("maxSize").GetInt32()
        );
        Assert.Equal(0, attachmentRoot.GetProperty("mimeTypes").GetArrayLength());
        Assert.Equal(0, attachmentRoot.GetProperty("thumbs").GetArrayLength());
        Assert.False(attachmentRoot.GetProperty("protected").GetBoolean());
        Assert.False(attachmentRoot.GetProperty("required").GetBoolean());

        var users = Assert.Single(schemas, schema => schema.Name == "users");
        Assert.Equal(PocketBaseCollectionType.Auth, users.Type);
        Assert.Equal(
            ["name", "avatar"],
            users.Fields.Select(field => field.Name)
        );
        Assert.True(users.AuthRule.IsConfigured);
        Assert.Equal(string.Empty, users.AuthRule.Value);
        Assert.True(users.Auth.PasswordAuthEnabled);
        Assert.Equal(["email"], users.Auth.IdentityFields);

        var avatar = Assert.IsType<PocketBaseFileFieldSchema>(
            Assert.Single(users.Fields, field => field.Name == "avatar")
        );
        Assert.Equal(1, avatar.MaxSelect);
        Assert.Equal(
            ["image/jpeg", "image/png", "image/svg+xml", "image/gif", "image/webp"],
            avatar.MimeTypes
        );

        Assert.DoesNotContain(
            tasks.Fields,
            field => field.Name is "id" or "created" or "updated" or "collectionId" or "collectionName"
        );
    }

    [Fact]
    public void BuildCollection_infers_types_and_honors_rules_and_overrides()
    {
        var schema = PocketBaseSchemaBuilder.BuildCollection(typeof(SampleModel));

        Assert.Equal("sample_collection", schema.Name);
        Assert.True(schema.ListRule.IsConfigured);
        Assert.Null(schema.ListRule.Value);
        Assert.True(schema.ViewRule.IsConfigured);
        Assert.Equal(string.Empty, schema.ViewRule.Value);
        Assert.True(schema.UpdateRule.IsConfigured);
        Assert.Equal("id = @request.auth.id", schema.UpdateRule.Value);
        Assert.False(schema.CreateRule.IsConfigured);

        Assert.Equal(
            [
                "title",
                "some_count",
                "ratio",
                "is_active",
                "last_seen_at",
                "tags",
                "status",
                "cover_image",
            ],
            schema.Fields.Select(field => field.Name)
        );

        Assert.IsType<PocketBaseTextFieldSchema>(GetField(schema, "title"));
        Assert.True(Assert.IsType<PocketBaseNumberFieldSchema>(GetField(schema, "some_count")).OnlyInt);
        Assert.False(Assert.IsType<PocketBaseNumberFieldSchema>(GetField(schema, "ratio")).OnlyInt);
        Assert.IsType<PocketBaseBoolFieldSchema>(GetField(schema, "is_active"));
        Assert.IsType<PocketBaseDateFieldSchema>(GetField(schema, "last_seen_at"));
        Assert.IsType<PocketBaseJsonFieldSchema>(GetField(schema, "tags"));

        var select = Assert.IsType<PocketBaseSelectFieldSchema>(GetField(schema, "status"));
        Assert.True(select.Required);
        Assert.Equal(["a", "b"], select.Values);
        Assert.Equal(2, select.MaxSelect);

        var cover = Assert.IsType<PocketBaseFileFieldSchema>(GetField(schema, "cover_image"));
        Assert.Equal(3, cover.MaxSelect);
        Assert.Equal(123, cover.MaxSize);
        Assert.Equal(["image/png"], cover.MimeTypes);
        Assert.Equal(["100x100"], cover.Thumbs);
        Assert.True(cover.Protected);
    }

    [Fact]
    public void BuildCollection_rejects_unsupported_and_invalid_definitions()
    {
        Assert.Throws<InvalidOperationException>(() =>
            PocketBaseSchemaBuilder.BuildCollection(typeof(UnsupportedModel))
        );
        Assert.Throws<InvalidOperationException>(() =>
            PocketBaseSchemaBuilder.BuildCollection(typeof(DuplicateFieldModel))
        );
        Assert.Throws<InvalidOperationException>(() =>
            PocketBaseSchemaBuilder.BuildCollection(typeof(MultipleAttributesModel))
        );
        Assert.Throws<InvalidOperationException>(() =>
            PocketBaseSchemaBuilder.BuildCollection(typeof(WrongClrTypeModel))
        );
        Assert.Throws<InvalidOperationException>(() =>
            PocketBaseSchemaBuilder.BuildCollection(typeof(EmptySelectModel))
        );
    }

    private static PocketBaseFieldSchema GetField(
        PocketBaseCollectionSchema schema,
        string name
    ) => Assert.Single(schema.Fields, field => field.Name == name);

    [PocketBaseCollection(
        "sample_collection",
        ListRule = null,
        ViewRule = "",
        UpdateRule = "id = @request.auth.id"
    )]
    private sealed class SampleModel : PocketBaseModel
    {
        public string Title { get; init; } = string.Empty;

        public int SomeCount { get; init; }

        public double Ratio { get; init; }

        public bool IsActive { get; init; }

        public DateTimeOffset? LastSeenAt { get; init; }

        public IReadOnlyList<string> Tags { get; init; } = [];

        [PocketBaseSelect(Values = ["a", "b"], MaxSelect = 2, Required = true)]
        [JsonPropertyName("status")]
        public string Status { get; init; } = "a";

        [PocketBaseFile(
            Name = "cover_image",
            MaxSelect = 3,
            MaxSize = 123,
            MimeTypes = ["image/png"],
            Thumbs = ["100x100"],
            Protected = true
        )]
        public IReadOnlyList<string> Cover { get; init; } = [];
    }

    [PocketBaseCollection("unsupported")]
    private sealed class UnsupportedModel : PocketBaseModel
    {
        public Guid Unsupported { get; init; }
    }

    [PocketBaseCollection("duplicate_fields")]
    private sealed class DuplicateFieldModel : PocketBaseModel
    {
        [JsonPropertyName("same")]
        public string First { get; init; } = string.Empty;

        [JsonPropertyName("same")]
        public string Second { get; init; } = string.Empty;
    }

    [PocketBaseCollection("multiple_attributes")]
    private sealed class MultipleAttributesModel : PocketBaseModel
    {
        [PocketBaseText]
        [PocketBaseFile]
        public string Value { get; init; } = string.Empty;
    }

    [PocketBaseCollection("wrong_clr_type")]
    private sealed class WrongClrTypeModel : PocketBaseModel
    {
        [PocketBaseFile]
        public int Value { get; init; }
    }

    [PocketBaseCollection("empty_select")]
    private sealed class EmptySelectModel : PocketBaseModel
    {
        [PocketBaseSelect]
        public string Value { get; init; } = string.Empty;
    }
}
