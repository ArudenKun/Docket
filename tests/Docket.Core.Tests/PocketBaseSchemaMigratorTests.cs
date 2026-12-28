using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Docket.Core.PocketBase.Models;
using Docket.Core.PocketBase.Schema;
using Docket.Core.Tests.Support;

namespace Docket.Core.Tests;

public sealed class PocketBaseSchemaMigratorTests
{
    [Fact]
    public async Task MigrateAsync_creates_missing_collections_in_dependency_order()
    {
        var schemas = PocketBaseSchemaBuilder.DiscoverModels(typeof(PocketBaseModel).Assembly);
        var lanes = Assert.Single(schemas, schema => schema.Name == "lanes");
        var tasks = Assert.Single(schemas, schema => schema.Name == "tasks");
        var users = Assert.Single(schemas, schema => schema.Name == "users");

        var stored = new List<JsonObject>();
        var postPayloads = new List<JsonObject>();
        var transport = new FakePocketBaseTransport
        {
            Handler = request =>
            {
                if (request.Path == "/api/collections" && request.Method == "GET")
                {
                    return JsonSerializer.SerializeToElement(
                        new
                        {
                            page = 1,
                            perPage = 500,
                            totalItems = stored.Count,
                            totalPages = 1,
                            items = stored,
                        }
                    );
                }

                if (request.Path == "/api/collections" && request.Method == "POST")
                {
                    var body = Assert.IsType<JsonObject>(request.Body);
                    postPayloads.Add((JsonObject)body.DeepClone());

                    var created = (JsonObject)body.DeepClone();
                    var name = body["name"]!.GetValue<string>();
                    created["id"] = name switch
                    {
                        "lanes" => "col_lanes",
                        "tasks" => "col_tasks",
                        _ => "col_users",
                    };
                    stored.Add(created);
                    return ToElement(created);
                }

                throw new InvalidOperationException(
                    $"Unexpected request {request.Method} {request.Path}."
                );
            },
        };

        var migrator = new PocketBaseSchemaMigrator(transport);
        var plan = await migrator.MigrateAsync([tasks, lanes, users]);

        Assert.Equal(
            ["users", "lanes", "tasks"],
            plan.Collections.Select(collection => collection.Name)
        );
        Assert.All(
            plan.Collections,
            collection =>
            {
                Assert.Equal(PocketBaseCollectionAction.Created, collection.Action);
                Assert.Contains("created", collection.AddedFields);
                Assert.Contains("updated", collection.AddedFields);
            }
        );
        Assert.Equal(3, plan.CreatedCount);

        Assert.Equal(["users", "lanes", "tasks"], postPayloads.Select(GetName));

        var lanesFields = postPayloads[1]["fields"]!.AsArray();
        Assert.Contains(
            lanesFields.OfType<JsonObject>(),
            field => field["name"]!.GetValue<string>() == "created" && field["type"]!.GetValue<string>() == "autodate"
        );
        Assert.Contains(
            lanesFields.OfType<JsonObject>(),
            field => field["name"]!.GetValue<string>() == "updated" && field["type"]!.GetValue<string>() == "autodate"
        );

        var tasksFields = postPayloads[2]["fields"]!.AsArray();
        var laneField = Assert.Single(
            tasksFields.OfType<JsonObject>(),
            field => field["name"]!.GetValue<string>() == "lane"
        );
        Assert.Equal("relation", laneField["type"]!.GetValue<string>());
        Assert.Equal("col_lanes", laneField["collectionId"]!.GetValue<string>());
        Assert.True(laneField["required"]!.GetValue<bool>());

        var attachmentsField = Assert.Single(
            tasksFields.OfType<JsonObject>(),
            field => field["name"]!.GetValue<string>() == "attachments"
        );
        Assert.Equal("file", attachmentsField["type"]!.GetValue<string>());
        Assert.Equal(10, attachmentsField["maxSelect"]!.GetValue<int>());
        Assert.Equal(5 * 1024 * 1024, attachmentsField["maxSize"]!.GetValue<int>());

        Assert.Single(transport.Requests, request => request.Method == "GET");
        Assert.Equal(3, transport.Requests.Count(request => request.Method == "POST"));
        Assert.DoesNotContain(transport.Requests, request => request.Method == "PATCH");
    }

    [Fact]
    public async Task MigrateAsync_dry_run_reports_changes_and_prune_is_opt_in()
    {
        var schema = PocketBaseSchemaBuilder.BuildCollection(typeof(WidgetsModel));
        var current = CreateExistingWidgetsCollection();
        var patchPayloads = new List<JsonObject>();
        var transport = new FakePocketBaseTransport();

        transport.Handler = request =>
        {
            if (request.Path == "/api/collections" && request.Method == "GET")
            {
                return JsonSerializer.SerializeToElement(
                    new
                    {
                        page = 1,
                        perPage = 500,
                        totalItems = 1,
                        totalPages = 1,
                        items = new[] { current },
                    }
                );
            }

            if (
                request.Path == "/api/collections/col_widgets"
                && request.Method == "PATCH"
            )
            {
                var body = Assert.IsType<JsonObject>(request.Body);
                patchPayloads.Add((JsonObject)body.DeepClone());

                var updated = (JsonObject)current.DeepClone();
                foreach (var (key, value) in body)
                    updated[key] = value?.DeepClone();

                updated["updated"] = "2026-12-25 12:00:00.000Z";
                current = updated;
                return ToElement(updated);
            }

            throw new InvalidOperationException(
                $"Unexpected request {request.Method} {request.Path}."
            );
        };

        var migrator = new PocketBaseSchemaMigrator(transport);

        var dryRun = await migrator.MigrateAsync(
            [schema],
            new PocketBaseMigrationOptions { DryRun = true }
        );

        var dryRunPlan = Assert.Single(dryRun.Collections);
        Assert.Equal(PocketBaseCollectionAction.Updated, dryRunPlan.Action);
        Assert.Equal(["title"], dryRunPlan.UpdatedFields);
        Assert.Equal(["status"], dryRunPlan.AddedFields);
        Assert.Equal(["legacy"], dryRunPlan.UndeclaredFields);
        Assert.Empty(dryRunPlan.RemovedFields);
        var ruleChange = Assert.Single(dryRunPlan.RuleChanges);
        Assert.Equal("listRule", ruleChange.Name);
        Assert.Null(ruleChange.OldValue);
        Assert.Equal(string.Empty, ruleChange.NewValue);
        Assert.DoesNotContain(transport.Requests, request => request.Method is "PATCH" or "POST");

        var dryRunPrune = await migrator.MigrateAsync(
            [schema],
            new PocketBaseMigrationOptions { DryRun = true, Prune = true }
        );

        var dryRunPrunePlan = Assert.Single(dryRunPrune.Collections);
        Assert.Equal(["legacy"], dryRunPrunePlan.RemovedFields);
        Assert.Contains("legacy", dryRunPrunePlan.UndeclaredFields);
        Assert.DoesNotContain(transport.Requests, request => request.Method is "PATCH" or "POST");

        var applied = await migrator.MigrateAsync([schema]);

        var appliedPlan = Assert.Single(applied.Collections);
        Assert.Equal(PocketBaseCollectionAction.Updated, appliedPlan.Action);
        Assert.Equal(["title"], appliedPlan.UpdatedFields);
        Assert.Equal(["status"], appliedPlan.AddedFields);
        Assert.Empty(appliedPlan.RemovedFields);
        Assert.Equal(["legacy"], appliedPlan.UndeclaredFields);

        var firstPatch = Assert.Single(patchPayloads);
        Assert.Equal(string.Empty, firstPatch["listRule"]!.GetValue<string>());
        Assert.False(firstPatch.ContainsKey("id"));
        Assert.False(firstPatch.ContainsKey("created"));
        Assert.False(firstPatch.ContainsKey("updated"));
        Assert.False(firstPatch.ContainsKey("system"));

        var patchedFields = firstPatch["fields"]!.AsArray();
        Assert.Contains(
            patchedFields.OfType<JsonObject>(),
            field => field["name"]!.GetValue<string>() == "id" && field["id"]!.GetValue<string>() == "text_id"
        );
        Assert.Contains(
            patchedFields.OfType<JsonObject>(),
            field => field["name"]!.GetValue<string>() == "legacy"
        );
        Assert.Contains(
            patchedFields.OfType<JsonObject>(),
            field => field["name"]!.GetValue<string>() == "created"
        );
        Assert.Contains(
            patchedFields.OfType<JsonObject>(),
            field => field["name"]!.GetValue<string>() == "updated"
        );

        var titleField = Assert.Single(
            patchedFields.OfType<JsonObject>(),
            field => field["name"]!.GetValue<string>() == "title"
        );
        Assert.True(titleField["required"]!.GetValue<bool>());
        Assert.Equal("f_title", titleField["id"]!.GetValue<string>());

        var statusField = Assert.Single(
            patchedFields.OfType<JsonObject>(),
            field => field["name"]!.GetValue<string>() == "status"
        );
        Assert.Equal("select", statusField["type"]!.GetValue<string>());
        Assert.Equal(
            ["open", "closed"],
            statusField["values"]!.AsArray().Select(value => value!.GetValue<string>())
        );

        var secondRun = await migrator.MigrateAsync([schema]);

        var secondRunPlan = Assert.Single(secondRun.Collections);
        Assert.Equal(PocketBaseCollectionAction.Unchanged, secondRunPlan.Action);
        Assert.Empty(secondRunPlan.UpdatedFields);
        Assert.Empty(secondRunPlan.AddedFields);
        Assert.Empty(secondRunPlan.RemovedFields);
        Assert.Equal(["legacy"], secondRunPlan.UndeclaredFields);
        Assert.Single(patchPayloads);

        var pruned = await migrator.MigrateAsync(
            [schema],
            new PocketBaseMigrationOptions { Prune = true }
        );

        var prunedPlan = Assert.Single(pruned.Collections);
        Assert.Equal(PocketBaseCollectionAction.Updated, prunedPlan.Action);
        Assert.Equal(["legacy"], prunedPlan.RemovedFields);

        Assert.Equal(2, patchPayloads.Count);
        var prunedFields = patchPayloads[1]["fields"]!.AsArray();
        Assert.DoesNotContain(
            prunedFields.OfType<JsonObject>(),
            field => field["name"]!.GetValue<string>() == "legacy"
        );
        Assert.Contains(
            prunedFields.OfType<JsonObject>(),
            field => field["name"]!.GetValue<string>() == "id" && field["id"]!.GetValue<string>() == "text_id"
        );
        Assert.Contains(
            prunedFields.OfType<JsonObject>(),
            field => field["name"]!.GetValue<string>() == "created"
        );
        Assert.Contains(
            prunedFields.OfType<JsonObject>(),
            field => field["name"]!.GetValue<string>() == "updated"
        );
    }

    [Fact]
    public async Task MigrateAsync_updates_auth_rules_and_password_auth_settings()
    {
        var schema = PocketBaseSchemaBuilder.BuildCollection(typeof(MembersV2Model));
        var current = JsonNode
            .Parse(
                """
                {
                  "id": "col_members",
                  "name": "members",
                  "type": "auth",
                  "system": false,
                  "listRule": null,
                  "viewRule": null,
                  "createRule": null,
                  "updateRule": null,
                  "deleteRule": null,
                  "authRule": "",
                  "manageRule": null,
                  "authAlert": { "enabled": true },
                  "passwordAuth": { "enabled": true, "identityFields": ["email"] },
                  "fields": [
                    { "id": "text_id", "name": "id", "type": "text", "system": true, "required": true, "hidden": false, "presentable": false },
                    { "id": "f_name", "name": "name", "type": "text", "system": false, "required": false, "hidden": false, "presentable": false, "min": 0, "max": 0, "pattern": "" },
                    { "id": "email_sys", "name": "email", "type": "email", "system": true, "required": true, "hidden": false, "presentable": false },
                    { "id": "f_created", "name": "created", "type": "autodate", "system": false, "hidden": false, "presentable": false, "onCreate": true, "onUpdate": false },
                    { "id": "f_updated", "name": "updated", "type": "autodate", "system": false, "hidden": false, "presentable": false, "onCreate": true, "onUpdate": true }
                  ],
                  "indexes": []
                }
                """
            )!
            .AsObject();
        var patchPayloads = new List<JsonObject>();
        var transport = new FakePocketBaseTransport();

        transport.Handler = request =>
        {
            if (request.Path == "/api/collections" && request.Method == "GET")
            {
                return JsonSerializer.SerializeToElement(
                    new
                    {
                        page = 1,
                        perPage = 500,
                        totalItems = 1,
                        totalPages = 1,
                        items = new[] { current },
                    }
                );
            }

            if (request.Path == "/api/collections/col_members" && request.Method == "PATCH")
            {
                var body = Assert.IsType<JsonObject>(request.Body);
                patchPayloads.Add((JsonObject)body.DeepClone());
                return ToElement(body);
            }

            throw new InvalidOperationException(
                $"Unexpected request {request.Method} {request.Path}."
            );
        };

        var plan = await new PocketBaseSchemaMigrator(transport).MigrateAsync([schema]);

        var collectionPlan = Assert.Single(plan.Collections);
        Assert.Equal(PocketBaseCollectionAction.Updated, collectionPlan.Action);
        Assert.Empty(collectionPlan.AddedFields);
        Assert.Empty(collectionPlan.UpdatedFields);
        Assert.Contains(
            collectionPlan.RuleChanges,
            change =>
                change.Name == "authRule"
                && change.OldValue == ""
                && change.NewValue == "id = @request.auth.id"
        );
        Assert.Contains(
            collectionPlan.AuthChanges,
            change =>
                change.Name == "passwordAuth.enabled"
                && change.OldValue == "true"
                && change.NewValue == "false"
        );
        Assert.Contains(
            collectionPlan.AuthChanges,
            change =>
                change.Name == "passwordAuth.identityFields"
                && change.OldValue == "[\"email\"]"
                && change.NewValue == "[\"email\", \"username\"]"
        );

        var payload = Assert.Single(patchPayloads);
        Assert.Equal("id = @request.auth.id", payload["authRule"]!.GetValue<string>());
        Assert.False(payload["passwordAuth"]!["enabled"]!.GetValue<bool>());
        Assert.Equal(
            ["email", "username"],
            payload["passwordAuth"]!["identityFields"]!.AsArray().Select(value => value!.GetValue<string>())
        );
        Assert.True(payload["authAlert"]!["enabled"]!.GetValue<bool>());
        Assert.Equal("auth", payload["type"]!.GetValue<string>());
    }

    [Fact]
    public async Task MigrateAsync_validates_duplicate_names_unknown_relations_and_new_cycles()
    {
        var emptyTransport = new FakePocketBaseTransport
        {
            Handler = request =>
            {
                if (request.Path == "/api/collections" && request.Method == "GET")
                    return EmptyCollectionsResponse();

                throw new InvalidOperationException(
                    $"Unexpected request {request.Method} {request.Path}."
                );
            },
        };
        var migrator = new PocketBaseSchemaMigrator(emptyTransport);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            migrator.MigrateAsync(
                [
                    PocketBaseSchemaBuilder.BuildCollection(typeof(DuplicateOneModel)),
                    PocketBaseSchemaBuilder.BuildCollection(typeof(DuplicateTwoModel)),
                ]
            )
        );

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            migrator.MigrateAsync(
                [PocketBaseSchemaBuilder.BuildCollection(typeof(UnknownRelationModel))]
            )
        );

        var cycleException = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            migrator.MigrateAsync(
                [
                    PocketBaseSchemaBuilder.BuildCollection(typeof(CycleAModel)),
                    PocketBaseSchemaBuilder.BuildCollection(typeof(CycleBModel)),
                ]
            )
        );
        Assert.Contains("Cyclic PocketBase relation dependency", cycleException.Message);

        var mismatchedCollection = CreateExistingCollection("col_mismatch", "mismatch");
        mismatchedCollection["type"] = "auth";
        var mismatchTransport = new FakePocketBaseTransport
        {
            Handler = request =>
            {
                if (request.Path == "/api/collections" && request.Method == "GET")
                {
                    return JsonSerializer.SerializeToElement(
                        new
                        {
                            page = 1,
                            perPage = 500,
                            totalItems = 1,
                            totalPages = 1,
                            items = new[] { mismatchedCollection },
                        }
                    );
                }

                throw new InvalidOperationException(
                    $"Unexpected request {request.Method} {request.Path}."
                );
            },
        };
        var mismatchException = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new PocketBaseSchemaMigrator(mismatchTransport).MigrateAsync(
                [PocketBaseSchemaBuilder.BuildCollection(typeof(MismatchModel))]
            )
        );
        Assert.Contains("exists with type 'auth'", mismatchException.Message);
    }

    [Fact]
    public async Task MigrateAsync_allows_cycles_between_existing_collections()
    {
        var existingA = CreateExistingCollection("col_cycle_a", "cycle_a");
        var existingB = CreateExistingCollection("col_cycle_b", "cycle_b");
        existingA["listRule"] = "secret";
        existingB["authRule"] = "auth-secret";
        var transport = new FakePocketBaseTransport
        {
            Handler = request =>
            {
                if (request.Path == "/api/collections" && request.Method == "GET")
                {
                    return JsonSerializer.SerializeToElement(
                        new
                        {
                            page = 1,
                            perPage = 500,
                            totalItems = 2,
                            totalPages = 1,
                            items = new[] { existingA, existingB },
                        }
                    );
                }

                throw new InvalidOperationException(
                    $"Unexpected request {request.Method} {request.Path}."
                );
            },
        };

        var plan = await new PocketBaseSchemaMigrator(transport).MigrateAsync(
            [
                PocketBaseSchemaBuilder.BuildCollection(typeof(CycleAModel)),
                PocketBaseSchemaBuilder.BuildCollection(typeof(CycleBModel)),
            ],
            new PocketBaseMigrationOptions { DryRun = true }
        );

        Assert.Equal(2, plan.UpdatedCount);
        Assert.All(
            plan.Collections,
            collection => Assert.NotEmpty(collection.AddedFields)
        );
        Assert.DoesNotContain(plan.Collections, collection => collection.RuleChanges.Count > 0);
    }

    [Fact]
    public async Task MigrateAsync_preserves_unconfigured_rules_and_auth_options()
    {
        var schema = PocketBaseSchemaBuilder.BuildCollection(typeof(UnconfiguredAuthModel));
        var current = JsonNode
            .Parse(
                """
                {
                  "id": "col_auth",
                  "name": "unconfigured_auth",
                  "type": "auth",
                  "system": false,
                  "listRule": "secret-list",
                  "viewRule": "secret-view",
                  "createRule": null,
                  "updateRule": null,
                  "deleteRule": null,
                  "authRule": "id = @request.auth.id",
                  "manageRule": "id = @request.auth.id",
                  "authAlert": { "enabled": false },
                  "passwordAuth": { "enabled": false, "identityFields": ["email"] },
                  "oauth2": { "enabled": false },
                  "fields": [
                    { "id": "text_id", "name": "id", "type": "text", "system": true, "required": true, "hidden": false, "presentable": false },
                    { "id": "f_name", "name": "name", "type": "text", "system": false, "required": false, "hidden": false, "presentable": false, "min": 0, "max": 0, "pattern": "" }
                  ],
                  "indexes": []
                }
                """
            )!
            .AsObject();
        var transport = new FakePocketBaseTransport
        {
            Handler = request =>
            {
                if (request.Path == "/api/collections" && request.Method == "GET")
                {
                    return JsonSerializer.SerializeToElement(
                        new
                        {
                            page = 1,
                            perPage = 500,
                            totalItems = 1,
                            totalPages = 1,
                            items = new[] { current },
                        }
                    );
                }

                throw new InvalidOperationException(
                    $"Unexpected request {request.Method} {request.Path}."
                );
            },
        };

        var plan = await new PocketBaseSchemaMigrator(transport).MigrateAsync([schema]);

        var collectionPlan = Assert.Single(plan.Collections);
        Assert.Equal(PocketBaseCollectionAction.Unchanged, collectionPlan.Action);
        Assert.Empty(collectionPlan.RuleChanges);
        Assert.Empty(collectionPlan.AuthChanges);
        Assert.Equal("secret-list", current["listRule"]!.GetValue<string>());
        Assert.Equal("secret-view", current["viewRule"]!.GetValue<string>());
        Assert.False(current["passwordAuth"]!["enabled"]!.GetValue<bool>());
        Assert.False(current["authAlert"]!["enabled"]!.GetValue<bool>());
    }

    [Fact]
    public async Task MigrateAsync_updates_view_query()
    {
        var schema = PocketBaseSchemaBuilder.BuildCollection(typeof(ViewV2Model));
        var current = CreateExistingCollection("col_view", "my_view");
        current["type"] = "view";
        current["viewQuery"] = "SELECT 1";
        var patchPayloads = new List<JsonObject>();
        var transport = new FakePocketBaseTransport();
        transport.Handler = request =>
        {
            if (request.Path == "/api/collections" && request.Method == "GET")
            {
                return JsonSerializer.SerializeToElement(
                    new
                    {
                        page = 1,
                        perPage = 500,
                        totalItems = 1,
                        totalPages = 1,
                        items = new[] { current },
                    }
                );
            }

            if (
                request.Path == "/api/collections/col_view"
                && request.Method == "PATCH"
            )
            {
                var body = Assert.IsType<JsonObject>(request.Body);
                patchPayloads.Add((JsonObject)body.DeepClone());
                return ToElement(body);
            }

            throw new InvalidOperationException(
                $"Unexpected request {request.Method} {request.Path}."
            );
        };

        var plan = await new PocketBaseSchemaMigrator(transport).MigrateAsync([schema]);

        var collectionPlan = Assert.Single(plan.Collections);
        Assert.Equal(PocketBaseCollectionAction.Updated, collectionPlan.Action);
        Assert.Empty(collectionPlan.AddedFields);
        Assert.Empty(collectionPlan.UpdatedFields);
        Assert.NotNull(collectionPlan.ViewQueryChange);
        Assert.Equal("SELECT 1", collectionPlan.ViewQueryChange!.OldValue);
        Assert.Equal("SELECT 2", collectionPlan.ViewQueryChange.NewValue);

        var payload = Assert.Single(patchPayloads);
        Assert.Equal("SELECT 2", payload["viewQuery"]!.GetValue<string>());
    }

    private static JsonElement EmptyCollectionsResponse() =>
        JsonSerializer.SerializeToElement(
            new
            {
                page = 1,
                perPage = 500,
                totalItems = 0,
                totalPages = 0,
                items = Array.Empty<object>(),
            }
        );

    private static JsonObject CreateExistingCollection(string id, string name) =>
        (JsonObject)
            JsonNode
                .Parse(
                    $$"""
                    {
                      "id": "{{id}}",
                      "name": "{{name}}",
                      "type": "base",
                      "system": false,
                      "listRule": null,
                      "viewRule": null,
                      "createRule": null,
                      "updateRule": null,
                      "deleteRule": null,
                      "fields": [
                        { "id": "text_id", "name": "id", "type": "text", "system": true, "required": true, "hidden": false, "presentable": false }
                      ],
                      "indexes": []
                    }
                    """
                )!
                .DeepClone();

    private static string GetName(JsonObject payload) =>
        payload["name"]!.GetValue<string>();

    private static JsonObject CreateExistingWidgetsCollection() =>
        JsonNode
            .Parse(
                """
                {
                  "id": "col_widgets",
                  "name": "widgets",
                  "type": "base",
                  "system": false,
                  "listRule": null,
                  "viewRule": null,
                  "createRule": null,
                  "updateRule": null,
                  "deleteRule": null,
                  "created": "2026-12-25 10:00:00.000Z",
                  "updated": "2026-12-25 10:00:00.000Z",
                  "fields": [
                    { "id": "text_id", "name": "id", "type": "text", "system": true, "required": true, "hidden": false, "presentable": false },
                    { "id": "f_title", "name": "title", "type": "text", "system": false, "required": false, "hidden": false, "presentable": false, "min": 0, "max": 0, "pattern": "" },
                    { "id": "f_legacy", "name": "legacy", "type": "text", "system": false, "required": false, "hidden": false, "presentable": false, "min": 0, "max": 0, "pattern": "" },
                    { "id": "f_created", "name": "created", "type": "autodate", "system": false, "hidden": false, "presentable": false, "onCreate": true, "onUpdate": false },
                    { "id": "f_updated", "name": "updated", "type": "autodate", "system": false, "hidden": false, "presentable": false, "onCreate": true, "onUpdate": true }
                  ],
                  "indexes": []
                }
                """
            )!
            .AsObject();

    private static JsonElement ToElement(JsonNode node) =>
        JsonDocument.Parse(node.ToJsonString()).RootElement.Clone();

    [PocketBaseCollection("widgets", ListRule = "")]
    private sealed class WidgetsModel : PocketBaseModel
    {
        [PocketBaseText(Required = true)]
        [JsonPropertyName("title")]
        public string Title { get; init; } = string.Empty;

        [PocketBaseSelect(Values = ["open", "closed"])]
        [JsonPropertyName("status")]
        public string Status { get; init; } = "open";
    }

    [PocketBaseCollection(
        "members",
        Type = PocketBaseCollectionType.Auth,
        AuthRule = "id = @request.auth.id",
        PasswordAuthEnabled = false,
        IdentityFields = ["email", "username"]
    )]
    private sealed class MembersV2Model : PocketBaseModel
    {
        [PocketBaseText]
        [JsonPropertyName("name")]
        public string Name { get; init; } = string.Empty;
    }

    [PocketBaseCollection("duplicates")]
    private sealed class DuplicateOneModel : PocketBaseModel
    {
        [PocketBaseText]
        [JsonPropertyName("name")]
        public string Name { get; init; } = string.Empty;
    }

    [PocketBaseCollection("duplicates")]
    private sealed class DuplicateTwoModel : PocketBaseModel
    {
        [PocketBaseText]
        [JsonPropertyName("name")]
        public string Name { get; init; } = string.Empty;
    }

    [PocketBaseCollection("unknown_relation")]
    private sealed class UnknownRelationModel : PocketBaseModel
    {
        [PocketBaseRelation("missing_target")]
        [JsonPropertyName("target")]
        public string Target { get; init; } = string.Empty;
    }

    [PocketBaseCollection("cycle_a")]
    private sealed class CycleAModel : PocketBaseModel
    {
        [PocketBaseRelation("cycle_b")]
        [JsonPropertyName("b")]
        public string BId { get; init; } = string.Empty;
    }

    [PocketBaseCollection("cycle_b")]
    private sealed class CycleBModel : PocketBaseModel
    {
        [PocketBaseRelation("cycle_a")]
        [JsonPropertyName("a")]
        public string AId { get; init; } = string.Empty;
    }

    [PocketBaseCollection("unconfigured_auth", Type = PocketBaseCollectionType.Auth)]
    private sealed class UnconfiguredAuthModel : PocketBaseModel
    {
        [PocketBaseText]
        [JsonPropertyName("name")]
        public string Name { get; init; } = string.Empty;
    }

    [PocketBaseCollection("my_view", Type = PocketBaseCollectionType.View, ViewQuery = "SELECT 2")]
    private sealed class ViewV2Model : PocketBaseModel { }

    [PocketBaseCollection("mismatch")]
    private sealed class MismatchModel : PocketBaseModel
    {
        [PocketBaseText]
        [JsonPropertyName("name")]
        public string Name { get; init; } = string.Empty;
    }
}
