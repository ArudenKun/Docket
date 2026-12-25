using System.Text.Json;
using System.Text.Json.Serialization;
using Docket.Core.PocketBase.Models;
using Docket.Core.PocketBase.Schema;
using PocketBase.SDK;
using PocketBase.SDK.Abstractions;

namespace Docket.Core.Tests.Integration;

public sealed class PocketBaseSchemaMigratorIntegrationTests
    : IClassFixture<PocketBaseServerFixture>
{
    private readonly PocketBaseServerFixture _fixture;

    public PocketBaseSchemaMigratorIntegrationTests(PocketBaseServerFixture fixture) =>
        _fixture = fixture;

    [Fact]
    public async Task MigrateAsync_updates_preserves_undeclared_fields_and_prunes_only_when_enabled()
    {
        var client = await _fixture.CreateClientAsync();
        var migrator = new PocketBaseSchemaMigrator(client);
        var v1 = PocketBaseSchemaBuilder.BuildCollection(typeof(WidgetV1Model));
        var v2 = PocketBaseSchemaBuilder.BuildCollection(typeof(WidgetV2Model));

        var createPlan = await migrator.MigrateAsync([v1]);
        var createResult = Assert.Single(createPlan.Collections);
        Assert.Equal(PocketBaseCollectionAction.Created, createResult.Action);
        Assert.Equal(["title", "legacy", "created", "updated"], createResult.AddedFields);

        var created = await GetCollectionAsync(client, "mig_widgets");
        var idFieldId = GetField(created, "id").GetProperty("id").GetString();
        var titleFieldId = GetField(created, "title").GetProperty("id").GetString();
        var legacyFieldId = GetField(created, "legacy").GetProperty("id").GetString();
        var createdFieldId = GetField(created, "created").GetProperty("id").GetString();
        var updatedFieldId = GetField(created, "updated").GetProperty("id").GetString();
        Assert.NotEqual(string.Empty, idFieldId);
        Assert.True(GetField(created, "id").GetProperty("system").GetBoolean());
        Assert.True(GetField(created, "created").GetProperty("onCreate").GetBoolean());
        Assert.False(GetField(created, "created").GetProperty("onUpdate").GetBoolean());
        Assert.True(GetField(created, "updated").GetProperty("onUpdate").GetBoolean());
        Assert.Equal(string.Empty, GetRule(created, "listRule"));

        var unchangedPlan = await migrator.MigrateAsync([v1]);
        var unchangedResult = Assert.Single(unchangedPlan.Collections);
        Assert.Equal(PocketBaseCollectionAction.Unchanged, unchangedResult.Action);
        Assert.Empty(unchangedResult.AddedFields);
        Assert.Empty(unchangedResult.UpdatedFields);
        Assert.Empty(unchangedResult.RemovedFields);

        var dryRunPlan = await migrator.MigrateAsync(
            [v2],
            new PocketBaseMigrationOptions { DryRun = true }
        );
        var dryRunResult = Assert.Single(dryRunPlan.Collections);
        Assert.Equal(PocketBaseCollectionAction.Updated, dryRunResult.Action);
        Assert.Equal(["status"], dryRunResult.AddedFields);
        Assert.Equal(["title"], dryRunResult.UpdatedFields);
        Assert.Equal(["legacy"], dryRunResult.UndeclaredFields);
        Assert.Empty(dryRunResult.RemovedFields);
        var dryRunRule = Assert.Single(dryRunResult.RuleChanges);
        Assert.Equal("listRule", dryRunRule.Name);
        Assert.Equal(string.Empty, dryRunRule.OldValue);
        Assert.Equal("id != ''", dryRunRule.NewValue);

        var afterDryRun = await GetCollectionAsync(client, "mig_widgets");
        Assert.Equal(string.Empty, GetRule(afterDryRun, "listRule"));
        Assert.Equal(0, GetField(afterDryRun, "title").GetProperty("max").GetInt32());
        Assert.False(HasField(afterDryRun, "status"));
        Assert.True(HasField(afterDryRun, "legacy"));

        var updatePlan = await migrator.MigrateAsync([v2]);
        var updateResult = Assert.Single(updatePlan.Collections);
        Assert.Equal(PocketBaseCollectionAction.Updated, updateResult.Action);
        Assert.Equal(["status"], updateResult.AddedFields);
        Assert.Equal(["title"], updateResult.UpdatedFields);
        Assert.Equal(["legacy"], updateResult.UndeclaredFields);

        var updated = await GetCollectionAsync(client, "mig_widgets");
        Assert.Equal("id != ''", GetRule(updated, "listRule"));
        Assert.Equal(titleFieldId, GetField(updated, "title").GetProperty("id").GetString());
        Assert.Equal(120, GetField(updated, "title").GetProperty("max").GetInt32());
        Assert.True(GetField(updated, "title").GetProperty("required").GetBoolean());
        var status = GetField(updated, "status");
        Assert.Equal("select", status.GetProperty("type").GetString());
        Assert.Equal(
            ["open", "closed"],
            status.GetProperty("values").EnumerateArray().Select(value => value.GetString())
        );
        Assert.True(HasField(updated, "legacy"));
        Assert.Equal(legacyFieldId, GetField(updated, "legacy").GetProperty("id").GetString());
        Assert.Equal(idFieldId, GetField(updated, "id").GetProperty("id").GetString());
        Assert.Equal(createdFieldId, GetField(updated, "created").GetProperty("id").GetString());
        Assert.Equal(updatedFieldId, GetField(updated, "updated").GetProperty("id").GetString());

        var secondUnchangedPlan = await migrator.MigrateAsync([v2]);
        var secondUnchangedResult = Assert.Single(secondUnchangedPlan.Collections);
        Assert.Equal(PocketBaseCollectionAction.Unchanged, secondUnchangedResult.Action);
        Assert.Equal(["legacy"], secondUnchangedResult.UndeclaredFields);

        var dryRunPrunePlan = await migrator.MigrateAsync(
            [v2],
            new PocketBaseMigrationOptions { DryRun = true, Prune = true }
        );
        var dryRunPruneResult = Assert.Single(dryRunPrunePlan.Collections);
        Assert.Equal(PocketBaseCollectionAction.Updated, dryRunPruneResult.Action);
        Assert.Equal(["legacy"], dryRunPruneResult.RemovedFields);
        Assert.True(HasField(await GetCollectionAsync(client, "mig_widgets"), "legacy"));

        var prunePlan = await migrator.MigrateAsync(
            [v2],
            new PocketBaseMigrationOptions { Prune = true }
        );
        var pruneResult = Assert.Single(prunePlan.Collections);
        Assert.Equal(PocketBaseCollectionAction.Updated, pruneResult.Action);
        Assert.Equal(["legacy"], pruneResult.RemovedFields);

        var pruned = await GetCollectionAsync(client, "mig_widgets");
        Assert.False(HasField(pruned, "legacy"));
        Assert.True(HasField(pruned, "id"));
        Assert.True(HasField(pruned, "created"));
        Assert.True(HasField(pruned, "updated"));
        Assert.True(HasField(pruned, "title"));
        Assert.True(HasField(pruned, "status"));
        Assert.Equal(idFieldId, GetField(pruned, "id").GetProperty("id").GetString());
        Assert.Equal(titleFieldId, GetField(pruned, "title").GetProperty("id").GetString());
        Assert.Equal(createdFieldId, GetField(pruned, "created").GetProperty("id").GetString());
        Assert.Equal(updatedFieldId, GetField(pruned, "updated").GetProperty("id").GetString());

        var finalPlan = await migrator.MigrateAsync(
            [v2],
            new PocketBaseMigrationOptions { Prune = true }
        );
        Assert.Equal(
            PocketBaseCollectionAction.Unchanged,
            Assert.Single(finalPlan.Collections).Action
        );
    }

    [Fact]
    public async Task MigrateAsync_creates_auth_collection_and_updates_auth_settings()
    {
        var client = await _fixture.CreateClientAsync();
        var migrator = new PocketBaseSchemaMigrator(client);
        var v1 = PocketBaseSchemaBuilder.BuildCollection(typeof(MembersV1Model));
        var v2 = PocketBaseSchemaBuilder.BuildCollection(typeof(MembersV2Model));

        var createPlan = await migrator.MigrateAsync([v1]);
        var createResult = Assert.Single(createPlan.Collections);
        Assert.Equal(PocketBaseCollectionAction.Created, createResult.Action);
        Assert.Equal(["name", "created", "updated"], createResult.AddedFields);

        var created = await GetCollectionAsync(client, "mig_members");
        Assert.Equal("auth", created.GetProperty("type").GetString());
        Assert.Equal(string.Empty, GetRule(created, "authRule"));
        Assert.True(created.GetProperty("passwordAuth").GetProperty("enabled").GetBoolean());
        Assert.Equal(
            ["email"],
            created
                .GetProperty("passwordAuth")
                .GetProperty("identityFields")
                .EnumerateArray()
                .Select(value => value.GetString())
        );
        Assert.True(HasField(created, "email"));
        Assert.Equal(1, CountFields(created, "email"));
        Assert.True(HasField(created, "password"));
        Assert.True(HasField(created, "tokenKey"));
        Assert.True(HasField(created, "emailVisibility"));
        Assert.True(HasField(created, "verified"));
        Assert.True(HasField(created, "name"));
        Assert.True(HasField(created, "created"));
        Assert.True(HasField(created, "updated"));

        var nameFieldId = GetField(created, "name").GetProperty("id").GetString();
        var emailFieldId = GetField(created, "email").GetProperty("id").GetString();
        var createdFieldId = GetField(created, "created").GetProperty("id").GetString();
        var updatedFieldId = GetField(created, "updated").GetProperty("id").GetString();
        var authAlertBefore = created.GetProperty("authAlert").GetRawText();

        var dryRunPlan = await migrator.MigrateAsync(
            [v2],
            new PocketBaseMigrationOptions { DryRun = true }
        );
        var dryRunResult = Assert.Single(dryRunPlan.Collections);
        Assert.Equal(PocketBaseCollectionAction.Updated, dryRunResult.Action);
        Assert.Contains(
            dryRunResult.RuleChanges,
            change =>
                change.Name == "authRule"
                && change.OldValue == string.Empty
                && change.NewValue == "id = @request.auth.id"
        );
        Assert.Contains(
            dryRunResult.AuthChanges,
            change =>
                change.Name == "passwordAuth.enabled"
                && change.OldValue == "true"
                && change.NewValue == "false"
        );
        Assert.Contains(
            dryRunResult.AuthChanges,
            change =>
                change.Name == "passwordAuth.identityFields"
                && change.OldValue == "[\"email\"]"
                && change.NewValue == "[\"email\", \"name\"]"
        );

        var afterDryRun = await GetCollectionAsync(client, "mig_members");
        Assert.Equal(string.Empty, GetRule(afterDryRun, "authRule"));
        Assert.True(afterDryRun.GetProperty("passwordAuth").GetProperty("enabled").GetBoolean());

        var updatePlan = await migrator.MigrateAsync([v2]);
        var updateResult = Assert.Single(updatePlan.Collections);
        Assert.Equal(PocketBaseCollectionAction.Updated, updateResult.Action);
        Assert.Empty(updateResult.AddedFields);
        Assert.Empty(updateResult.UpdatedFields);

        var updated = await GetCollectionAsync(client, "mig_members");
        Assert.Equal("auth", updated.GetProperty("type").GetString());
        Assert.Equal("id = @request.auth.id", GetRule(updated, "authRule"));
        Assert.False(updated.GetProperty("passwordAuth").GetProperty("enabled").GetBoolean());
        Assert.Equal(
            ["email", "name"],
            updated
                .GetProperty("passwordAuth")
                .GetProperty("identityFields")
                .EnumerateArray()
                .Select(value => value.GetString())
        );
        Assert.Equal(authAlertBefore, updated.GetProperty("authAlert").GetRawText());
        Assert.Equal(1, CountFields(updated, "email"));
        Assert.Equal(nameFieldId, GetField(updated, "name").GetProperty("id").GetString());
        Assert.Equal(emailFieldId, GetField(updated, "email").GetProperty("id").GetString());
        Assert.Equal(createdFieldId, GetField(updated, "created").GetProperty("id").GetString());
        Assert.Equal(updatedFieldId, GetField(updated, "updated").GetProperty("id").GetString());
        Assert.True(HasField(updated, "password"));
        Assert.True(HasField(updated, "tokenKey"));
        Assert.True(HasField(updated, "emailVisibility"));
        Assert.True(HasField(updated, "verified"));

        var secondPlan = await migrator.MigrateAsync([v2]);
        Assert.Equal(
            PocketBaseCollectionAction.Unchanged,
            Assert.Single(secondPlan.Collections).Action
        );
    }

    [Fact]
    public async Task MigrateAsync_orders_new_relation_dependencies()
    {
        var client = await _fixture.CreateClientAsync();
        var migrator = new PocketBaseSchemaMigrator(client);
        var parent = PocketBaseSchemaBuilder.BuildCollection(typeof(ParentModel));
        var child = PocketBaseSchemaBuilder.BuildCollection(typeof(ChildModel));

        var plan = await migrator.MigrateAsync([child, parent]);

        Assert.Equal(["mig_parent", "mig_child"], plan.Collections.Select(c => c.Name));
        Assert.All(
            plan.Collections,
            collection =>
                Assert.Equal(PocketBaseCollectionAction.Created, collection.Action)
        );

        var parentCollection = await GetCollectionAsync(client, "mig_parent");
        var childCollection = await GetCollectionAsync(client, "mig_child");
        var parentId = parentCollection.GetProperty("id").GetString();
        var relation = GetField(childCollection, "parent");
        Assert.Equal("relation", relation.GetProperty("type").GetString());
        Assert.Equal(parentId, relation.GetProperty("collectionId").GetString());
        Assert.Equal(1, relation.GetProperty("maxSelect").GetInt32());
        Assert.True(relation.GetProperty("required").GetBoolean());

        var secondPlan = await migrator.MigrateAsync([child, parent]);
        Assert.All(
            secondPlan.Collections,
            collection =>
                Assert.Equal(PocketBaseCollectionAction.Unchanged, collection.Action)
        );

        var updatedChildSchema = PocketBaseSchemaBuilder.BuildCollection(
            typeof(ChildV2Model)
        );
        var updatePlan = await migrator.MigrateAsync([updatedChildSchema]);
        Assert.Equal(
            PocketBaseCollectionAction.Updated,
            Assert.Single(updatePlan.Collections).Action
        );

        var updatedChild = await GetCollectionAsync(client, "mig_child");
        Assert.Equal(
            parentId,
            GetField(updatedChild, "parent").GetProperty("collectionId").GetString()
        );
        Assert.Equal(
            2,
            GetField(updatedChild, "parent").GetProperty("maxSelect").GetInt32()
        );
    }

    private static async Task<JsonElement> GetCollectionAsync(
        PocketBaseClient client,
        string name
    )
    {
        var response = await client.SendAsync(
            "/api/collections",
            new SendOptions
            {
                Method = HttpMethod.Get,
                Query = new Dictionary<string, object?> { ["perPage"] = 500 },
            }
        );

        foreach (var item in response.GetProperty("items").EnumerateArray())
        {
            if (item.GetProperty("name").GetString() == name)
                return item.Clone();
        }

        throw new InvalidOperationException($"Collection '{name}' was not found.");
    }

    private static JsonElement GetField(JsonElement collection, string name)
    {
        foreach (var field in collection.GetProperty("fields").EnumerateArray())
        {
            if (field.GetProperty("name").GetString() == name)
                return field;
        }

        throw new InvalidOperationException($"Field '{name}' was not found.");
    }

    private static bool HasField(JsonElement collection, string name)
    {
        foreach (var field in collection.GetProperty("fields").EnumerateArray())
        {
            if (field.GetProperty("name").GetString() == name)
                return true;
        }

        return false;
    }

    private static int CountFields(JsonElement collection, string name)
    {
        var count = 0;

        foreach (var field in collection.GetProperty("fields").EnumerateArray())
        {
            if (field.GetProperty("name").GetString() == name)
                count++;
        }

        return count;
    }

    private static string? GetRule(JsonElement collection, string name)
    {
        var property = collection.GetProperty(name);
        return property.ValueKind == JsonValueKind.Null ? null : property.GetString();
    }

    [PocketBaseCollection("mig_widgets", ListRule = "")]
    private sealed class WidgetV1Model : PocketBaseModel
    {
        [PocketBaseText(Required = true)]
        [JsonPropertyName("title")]
        public string Title { get; init; } = string.Empty;

        [PocketBaseText]
        [JsonPropertyName("legacy")]
        public string? Legacy { get; init; }
    }

    [PocketBaseCollection("mig_widgets", ListRule = "id != ''")]
    private sealed class WidgetV2Model : PocketBaseModel
    {
        [PocketBaseText(Required = true, Max = 120)]
        [JsonPropertyName("title")]
        public string Title { get; init; } = string.Empty;

        [PocketBaseSelect(Values = ["open", "closed"])]
        [JsonPropertyName("status")]
        public string Status { get; init; } = "open";
    }

    [PocketBaseCollection(
        "mig_members",
        Type = PocketBaseCollectionType.Auth,
        AuthRule = "",
        PasswordAuthEnabled = true,
        IdentityFields = ["email"]
    )]
    private sealed class MembersV1Model : PocketBaseModel
    {
        [PocketBaseText]
        [JsonPropertyName("name")]
        public string Name { get; init; } = string.Empty;
    }

    [PocketBaseCollection(
        "mig_members",
        Type = PocketBaseCollectionType.Auth,
        AuthRule = "id = @request.auth.id",
        PasswordAuthEnabled = false,
        IdentityFields = ["email", "name"]
    )]
    private sealed class MembersV2Model : PocketBaseModel
    {
        [PocketBaseText]
        [JsonPropertyName("name")]
        public string Name { get; init; } = string.Empty;
    }

    [PocketBaseCollection("mig_parent")]
    private sealed class ParentModel : PocketBaseModel
    {
        [PocketBaseText(Required = true)]
        [JsonPropertyName("title")]
        public string Title { get; init; } = string.Empty;
    }

    [PocketBaseCollection("mig_child")]
    private sealed class ChildModel : PocketBaseModel
    {
        [PocketBaseRelation("mig_parent", Required = true)]
        [JsonPropertyName("parent")]
        public string ParentId { get; init; } = string.Empty;

        [PocketBaseText]
        [JsonPropertyName("title")]
        public string Title { get; init; } = string.Empty;
    }

    [PocketBaseCollection("mig_child")]
    private sealed class ChildV2Model : PocketBaseModel
    {
        [PocketBaseRelation("mig_parent", Required = true, MaxSelect = 2)]
        [JsonPropertyName("parent")]
        public IReadOnlyList<string> ParentIds { get; init; } = [];

        [PocketBaseText]
        [JsonPropertyName("title")]
        public string Title { get; init; } = string.Empty;
    }
}
