using System.Text.Json;
using System.Text.Json.Nodes;
using PocketBase.SDK.Abstractions;

namespace Docket.Core.PocketBase.Schema;

public sealed class PocketBaseSchemaMigrator
{
    private const int PageSize = 500;

    private static readonly HashSet<string> ProtectedFieldNames = ["id", "created", "updated"];

    private static readonly HashSet<string> AuthSystemFieldNames =
    [
        "email",
        "password",
        "tokenKey",
        "emailVisibility",
        "verified",
    ];

    private static readonly JsonSerializerOptions JsonSerializerOptions = new(
        JsonSerializerDefaults.Web
    )
    { };

    private readonly IPocketBaseTransport _transport;

    public PocketBaseSchemaMigrator(IPocketBaseTransport transport)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
    }

    public async Task<PocketBaseMigrationPlan> MigrateAsync(
        IReadOnlyList<PocketBaseCollectionSchema> schemas,
        PocketBaseMigrationOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(schemas);
        options ??= new PocketBaseMigrationOptions();

        var existing = await LoadCollectionsAsync(cancellationToken).ConfigureAwait(false);
        ValidateSchemas(schemas, existing);

        var existingNames = existing.Keys.ToHashSet(StringComparer.Ordinal);
        var ordered = SortByDependencies(schemas, existingNames);
        var plan = new PocketBaseMigrationPlan();

        var collectionIds = existing.ToDictionary(
            pair => pair.Key,
            pair => GetRequiredString(pair.Value, "id"),
            StringComparer.Ordinal
        );

        foreach (var schema in ordered)
        {
            if (existing.TryGetValue(schema.Name, out var existingCollection))
            {
                var (collectionPlan, payload) = BuildUpdatePlan(
                    schema,
                    existingCollection,
                    collectionIds,
                    options
                );

                if (payload is not null)
                {
                    collectionPlan.Action = PocketBaseCollectionAction.Updated;

                    if (!options.DryRun)
                    {
                        await PatchCollectionAsync(
                                GetRequiredString(existingCollection, "id"),
                                payload,
                                cancellationToken
                            )
                            .ConfigureAwait(false);
                    }
                }
                else
                {
                    collectionPlan.Action = PocketBaseCollectionAction.Unchanged;
                }

                plan.Collections.Add(collectionPlan);
            }
            else
            {
                var collectionPlan = BuildCreatePlan(schema);

                if (options.DryRun)
                {
                    collectionIds[schema.Name] = $"<new:{schema.Name}>";
                }
                else
                {
                    var payload = BuildCreatePayload(schema, collectionIds);
                    var created = await PostCollectionAsync(payload, cancellationToken)
                        .ConfigureAwait(false);

                    collectionIds[schema.Name] = GetRequiredString(created, "id");
                    existing[schema.Name] = created;
                }

                plan.Collections.Add(collectionPlan);
            }
        }

        return plan;
    }

    private static PocketBaseCollectionPlan BuildCreatePlan(PocketBaseCollectionSchema schema)
    {
        var plan = new PocketBaseCollectionPlan
        {
            Name = schema.Name,
            Type = schema.Type,
            Action = PocketBaseCollectionAction.Created,
        };

        foreach (var field in schema.Fields)
            plan.AddedFields.Add(field.Name);

        if (schema.Type != PocketBaseCollectionType.View)
        {
            plan.AddedFields.Add("created");
            plan.AddedFields.Add("updated");
        }

        return plan;
    }

    private static (PocketBaseCollectionPlan Plan, JsonObject? Payload) BuildUpdatePlan(
        PocketBaseCollectionSchema schema,
        JsonObject existing,
        IReadOnlyDictionary<string, string> collectionIds,
        PocketBaseMigrationOptions options
    )
    {
        var plan = new PocketBaseCollectionPlan { Name = schema.Name, Type = schema.Type };
        var payload = CopyCollectionForUpdate(existing);
        var changed = false;

        changed |= ApplyRuleIfChanged(existing, payload, plan, "listRule", schema.ListRule);
        changed |= ApplyRuleIfChanged(existing, payload, plan, "viewRule", schema.ViewRule);
        changed |= ApplyRuleIfChanged(existing, payload, plan, "createRule", schema.CreateRule);
        changed |= ApplyRuleIfChanged(existing, payload, plan, "updateRule", schema.UpdateRule);
        changed |= ApplyRuleIfChanged(existing, payload, plan, "deleteRule", schema.DeleteRule);

        if (schema.Type == PocketBaseCollectionType.Auth)
        {
            changed |= ApplyRuleIfChanged(existing, payload, plan, "authRule", schema.AuthRule);
            changed |= ApplyRuleIfChanged(existing, payload, plan, "manageRule", schema.ManageRule);
            changed |= ApplyAuthChanges(existing, payload, plan, schema);
        }

        if (schema.Type == PocketBaseCollectionType.View)
        {
            var existingViewQuery = GetNullableString(
                existing.TryGetPropertyValue("viewQuery", out var viewQueryNode)
                    ? viewQueryNode
                    : null
            );

            if (!string.Equals(existingViewQuery, schema.ViewQuery, StringComparison.Ordinal))
            {
                payload["viewQuery"] = schema.ViewQuery ?? string.Empty;
                plan.ViewQueryChange = new PocketBaseSettingChange(
                    "viewQuery",
                    existingViewQuery,
                    schema.ViewQuery ?? string.Empty
                );
                changed = true;
            }
        }
        else
        {
            var (fields, fieldsChanged) = BuildUpdatedFields(
                schema,
                existing,
                collectionIds,
                options,
                plan
            );

            if (fieldsChanged)
            {
                payload["fields"] = fields;
                changed = true;
            }
        }

        return (plan, changed ? payload : null);
    }

    private static (JsonArray Fields, bool Changed) BuildUpdatedFields(
        PocketBaseCollectionSchema schema,
        JsonObject existing,
        IReadOnlyDictionary<string, string> collectionIds,
        PocketBaseMigrationOptions options,
        PocketBaseCollectionPlan plan
    )
    {
        var desiredFields = schema.Fields.ToDictionary(field => field.Name, StringComparer.Ordinal);

        var existingFields =
            existing.TryGetPropertyValue("fields", out var fieldsNode)
            && fieldsNode is JsonArray array
                ? array
                : new JsonArray();

        var updatedFields = new JsonArray();
        var seenDesired = new HashSet<string>(StringComparer.Ordinal);
        var changed = false;

        foreach (var node in existingFields)
        {
            if (node is not JsonObject existingField)
            {
                updatedFields.Add(node?.DeepClone());
                continue;
            }

            var name = GetNullableString(
                existingField.TryGetPropertyValue("name", out var nameNode) ? nameNode : null
            ) ?? string.Empty;

            if (IsProtectedExistingField(schema.Type, existingField, name))
            {
                if (desiredFields.ContainsKey(name))
                    seenDesired.Add(name);

                updatedFields.Add(existingField.DeepClone());
                continue;
            }

            if (!desiredFields.TryGetValue(name, out var desiredField))
            {
                plan.UndeclaredFields.Add(name);

                if (options.Prune)
                {
                    plan.RemovedFields.Add(name);
                    changed = true;
                    continue;
                }

                updatedFields.Add(existingField.DeepClone());
                continue;
            }

            seenDesired.Add(name);

            var desiredJson = desiredField.ToJson(ResolveRelationId(desiredField, collectionIds));

            if (FieldsMatch(existingField, desiredJson))
            {
                updatedFields.Add(existingField.DeepClone());
            }
            else
            {
                updatedFields.Add(MergeField(existingField, desiredJson));
                plan.UpdatedFields.Add(name);
                changed = true;
            }
        }

        foreach (var desiredField in schema.Fields)
        {
            if (!seenDesired.Add(desiredField.Name))
                continue;

            updatedFields.Add(desiredField.ToJson(ResolveRelationId(desiredField, collectionIds)));
            plan.AddedFields.Add(desiredField.Name);
            changed = true;
        }

        return (updatedFields, changed);
    }

    private static bool ApplyRuleIfChanged(
        JsonObject existing,
        JsonObject payload,
        PocketBaseCollectionPlan plan,
        string propertyName,
        PocketBaseRuleSetting setting
    )
    {
        if (!setting.IsConfigured)
            return false;

        var existingValue = GetNullableString(
            existing.TryGetPropertyValue(propertyName, out var existingNode) ? existingNode : null
        );

        if (string.Equals(existingValue, setting.Value, StringComparison.Ordinal))
            return false;

        payload[propertyName] = ToNullableJsonValue(setting.Value);
        plan.RuleChanges.Add(
            new PocketBaseSettingChange(propertyName, existingValue, setting.Value)
        );
        return true;
    }

    private static bool ApplyAuthChanges(
        JsonObject existing,
        JsonObject payload,
        PocketBaseCollectionPlan plan,
        PocketBaseCollectionSchema schema
    )
    {
        if (!schema.Auth.IsConfigured)
            return false;

        var existingPasswordAuth = existing.TryGetPropertyValue(
            "passwordAuth",
            out var passwordAuthNode
        )
            ? passwordAuthNode as JsonObject
            : null;

        var existingEnabled =
            existingPasswordAuth?.TryGetPropertyValue("enabled", out var enabledNode) != true
            || enabledNode is not JsonValue enabledValue
            || !enabledValue.TryGetValue<bool>(out var enabled)
            || enabled;

        var existingIdentityFields =
            existingPasswordAuth?.TryGetPropertyValue("identityFields", out var identityNode)
                == true
            && identityNode is JsonArray identityArray
                ? ReadStringArray(identityArray)
                : ["email"];

        var desiredEnabled = schema.Auth.PasswordAuthEnabled ?? existingEnabled;
        var desiredIdentityFields = schema.Auth.IdentityFields ?? existingIdentityFields;

        var enabledChanged = desiredEnabled != existingEnabled;
        var identityChanged = !desiredIdentityFields.SequenceEqual(
            existingIdentityFields,
            StringComparer.Ordinal
        );

        if (!enabledChanged && !identityChanged)
            return false;

        payload["passwordAuth"] = new JsonObject
        {
            ["enabled"] = desiredEnabled,
            ["identityFields"] = PocketBaseSchemaJson.ToJsonArray(desiredIdentityFields),
        };

        if (enabledChanged)
        {
            plan.AuthChanges.Add(
                new PocketBaseSettingChange(
                    "passwordAuth.enabled",
                    existingEnabled ? "true" : "false",
                    desiredEnabled ? "true" : "false"
                )
            );
        }

        if (identityChanged)
        {
            plan.AuthChanges.Add(
                new PocketBaseSettingChange(
                    "passwordAuth.identityFields",
                    FormatStringArray(existingIdentityFields),
                    FormatStringArray(desiredIdentityFields)
                )
            );
        }

        return true;
    }

    private static JsonObject BuildCreatePayload(
        PocketBaseCollectionSchema schema,
        IReadOnlyDictionary<string, string> collectionIds
    )
    {
        var payload = new JsonObject
        {
            ["name"] = schema.Name,
            ["type"] = schema.Type.ToWireType(),
        };

        ApplyCreateRules(schema, payload);

        if (schema.Type == PocketBaseCollectionType.Auth)
        {
            var enabled = schema.Auth.PasswordAuthEnabled ?? true;
            var identityFields = schema.Auth.IdentityFields ?? ["email"];

            payload["passwordAuth"] = new JsonObject
            {
                ["enabled"] = enabled,
                ["identityFields"] = PocketBaseSchemaJson.ToJsonArray(identityFields),
            };
        }

        if (schema.Type == PocketBaseCollectionType.View)
        {
            payload["viewQuery"] = schema.ViewQuery ?? string.Empty;
            return payload;
        }

        var fields = new JsonArray();

        foreach (var field in schema.Fields)
        {
            fields.Add(field.ToJson(ResolveRelationId(field, collectionIds)));
        }

        fields.Add(CreateAutodateField("created", onUpdate: false));
        fields.Add(CreateAutodateField("updated", onUpdate: true));
        payload["fields"] = fields;

        return payload;
    }

    private static void ApplyCreateRules(PocketBaseCollectionSchema schema, JsonObject payload)
    {
        SetRuleIfConfigured(payload, "listRule", schema.ListRule);
        SetRuleIfConfigured(payload, "viewRule", schema.ViewRule);
        SetRuleIfConfigured(payload, "createRule", schema.CreateRule);
        SetRuleIfConfigured(payload, "updateRule", schema.UpdateRule);
        SetRuleIfConfigured(payload, "deleteRule", schema.DeleteRule);

        if (schema.Type == PocketBaseCollectionType.Auth)
        {
            SetRuleIfConfigured(payload, "authRule", schema.AuthRule);
            SetRuleIfConfigured(payload, "manageRule", schema.ManageRule);
        }
    }

    private static void SetRuleIfConfigured(
        JsonObject payload,
        string propertyName,
        PocketBaseRuleSetting setting
    )
    {
        if (setting.IsConfigured)
            payload[propertyName] = ToNullableJsonValue(setting.Value);
    }

    private static JsonObject CreateAutodateField(string name, bool onUpdate) =>
        new()
        {
            ["name"] = name,
            ["type"] = "autodate",
            ["onCreate"] = true,
            ["onUpdate"] = onUpdate,
        };

    private static JsonObject CopyCollectionForUpdate(JsonObject existing)
    {
        var payload = new JsonObject();

        foreach (var (key, value) in existing)
        {
            if (key is "id" or "created" or "updated" or "system")
                continue;

            payload[key] = value?.DeepClone();
        }

        return payload;
    }

    private static bool IsProtectedExistingField(
        PocketBaseCollectionType collectionType,
        JsonObject field,
        string name
    )
    {
        if (
            field.TryGetPropertyValue("system", out var systemNode)
            && systemNode is JsonValue systemValue
            && systemValue.TryGetValue<bool>(out var isSystem)
            && isSystem
        )
        {
            return true;
        }

        if (ProtectedFieldNames.Contains(name))
            return true;

        return collectionType == PocketBaseCollectionType.Auth
            && AuthSystemFieldNames.Contains(name);
    }

    private static bool FieldsMatch(JsonObject existingField, JsonObject desiredField)
    {
        foreach (var (key, desiredValue) in desiredField)
        {
            var existingValue = existingField.TryGetPropertyValue(key, out var node) ? node : null;

            if (!JsonValuesEqual(existingValue, desiredValue))
                return false;
        }

        return true;
    }

    private static JsonObject MergeField(JsonObject existingField, JsonObject desiredField)
    {
        var existingType = GetNullableString(
            existingField.TryGetPropertyValue("type", out var existingTypeNode)
                ? existingTypeNode
                : null
        );
        var desiredType = GetNullableString(
            desiredField.TryGetPropertyValue("type", out var desiredTypeNode)
                ? desiredTypeNode
                : null
        );

        if (!string.Equals(existingType, desiredType, StringComparison.Ordinal))
        {
            var replacement = (JsonObject)desiredField.DeepClone();

            if (existingField.TryGetPropertyValue("id", out var idNode) && idNode is not null)
            {
                replacement["id"] = idNode.DeepClone();
            }

            if (existingField.TryGetPropertyValue("help", out var helpNode) && helpNode is not null)
            {
                replacement["help"] = helpNode.DeepClone();
            }

            return replacement;
        }

        var merged = (JsonObject)existingField.DeepClone();

        foreach (var (key, value) in desiredField)
            merged[key] = value?.DeepClone();

        return merged;
    }

    private static bool JsonValuesEqual(JsonNode? existing, JsonNode? desired)
    {
        var existingIsNull = existing is null || existing.GetValueKind() == JsonValueKind.Null;
        var desiredIsNull = desired is null || desired.GetValueKind() == JsonValueKind.Null;

        if (existingIsNull || desiredIsNull)
            return existingIsNull && desiredIsNull;

        return JsonNode.DeepEquals(existing, desired);
    }

    private static string ResolveRelationId(
        PocketBaseFieldSchema field,
        IReadOnlyDictionary<string, string> collectionIds
    )
    {
        if (field is not PocketBaseRelationFieldSchema relation)
            return string.Empty;

        if (
            !collectionIds.TryGetValue(relation.TargetCollection, out var collectionId)
            || string.IsNullOrEmpty(collectionId)
        )
        {
            throw new InvalidOperationException(
                $"Unable to resolve collection id for relation field '{relation.Name}' -> '{relation.TargetCollection}'."
            );
        }

        return collectionId;
    }

    private static void ValidateSchemas(
        IReadOnlyList<PocketBaseCollectionSchema> schemas,
        IReadOnlyDictionary<string, JsonObject> existing
    )
    {
        var schemasByName = new Dictionary<string, PocketBaseCollectionSchema>(
            StringComparer.Ordinal
        );

        foreach (var schema in schemas)
        {
            if (!schemasByName.TryAdd(schema.Name, schema))
            {
                throw new InvalidOperationException(
                    $"Multiple models declare PocketBase collection '{schema.Name}'."
                );
            }
        }

        foreach (var schema in schemas)
        {
            if (existing.TryGetValue(schema.Name, out var existingCollection))
            {
                var existingType = GetNullableString(
                    existingCollection.TryGetPropertyValue("type", out var typeNode)
                        ? typeNode
                        : null
                );

                if (
                    !string.Equals(existingType, schema.Type.ToWireType(), StringComparison.Ordinal)
                )
                {
                    throw new InvalidOperationException(
                        $"Collection '{schema.Name}' exists with type '{existingType}' but model "
                            + $"'{schema.ModelType.FullName}' declares '{schema.Type.ToWireType()}'."
                    );
                }
            }

            if (schema.Type == PocketBaseCollectionType.View)
            {
                if (string.IsNullOrWhiteSpace(schema.ViewQuery))
                {
                    throw new InvalidOperationException(
                        $"View collection '{schema.Name}' must configure a view query."
                    );
                }

                if (schema.Fields.Count > 0)
                {
                    throw new InvalidOperationException(
                        $"View collection '{schema.Name}' cannot declare fields."
                    );
                }
            }
            else if (!string.IsNullOrWhiteSpace(schema.ViewQuery))
            {
                throw new InvalidOperationException(
                    $"Collection '{schema.Name}' configures a view query on a non-view collection."
                );
            }

            if (
                schema.Type != PocketBaseCollectionType.Auth
                && (
                    schema.AuthRule.IsConfigured
                    || schema.ManageRule.IsConfigured
                    || schema.Auth.IsConfigured
                )
            )
            {
                throw new InvalidOperationException(
                    $"Collection '{schema.Name}' configures auth options on a non-auth collection."
                );
            }

            foreach (var relation in schema.Fields.OfType<PocketBaseRelationFieldSchema>())
            {
                if (
                    !schemasByName.ContainsKey(relation.TargetCollection)
                    && !existing.ContainsKey(relation.TargetCollection)
                )
                {
                    throw new InvalidOperationException(
                        $"Collection '{schema.Name}' field '{relation.Name}' references unknown collection '{relation.TargetCollection}'."
                    );
                }
            }
        }
    }

    private static List<PocketBaseCollectionSchema> SortByDependencies(
        IReadOnlyList<PocketBaseCollectionSchema> schemas,
        IReadOnlySet<string> existingNames
    )
    {
        var byName = schemas.ToDictionary(schema => schema.Name, StringComparer.Ordinal);
        var result = new List<PocketBaseCollectionSchema>();
        var state = new Dictionary<string, int>(StringComparer.Ordinal);
        var stack = new List<string>();

        void Visit(PocketBaseCollectionSchema schema)
        {
            if (state.TryGetValue(schema.Name, out var currentState))
            {
                if (currentState == 2)
                    return;

                if (currentState == 1)
                {
                    var cycleStart = stack.IndexOf(schema.Name);
                    var cycle = stack.Skip(cycleStart).Append(schema.Name);
                    throw new InvalidOperationException(
                        $"Cyclic PocketBase relation dependency: {string.Join(" -> ", cycle)}."
                    );
                }
            }

            state[schema.Name] = 1;
            stack.Add(schema.Name);

            // Existing collections already have known ids, so only dependencies on
            // collections that will be created in this run constrain the order.
            foreach (
                var dependencyName in schema
                    .RelationTargets.Where(name =>
                        byName.ContainsKey(name) && !existingNames.Contains(name)
                    )
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(name => name, StringComparer.Ordinal)
            )
            {
                Visit(byName[dependencyName]);
            }

            stack.RemoveAt(stack.Count - 1);
            state[schema.Name] = 2;
            result.Add(schema);
        }

        foreach (var schema in schemas.OrderBy(schema => schema.Name, StringComparer.Ordinal))
        {
            Visit(schema);
        }

        return result;
    }

    private async Task<Dictionary<string, JsonObject>> LoadCollectionsAsync(
        CancellationToken cancellationToken
    )
    {
        var collections = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        var page = 1;

        while (true)
        {
            var options = new SendOptions
            {
                Method = HttpMethod.Get,
                Query = new Dictionary<string, object?> { ["page"] = page, ["perPage"] = PageSize },
            };

            var response = await _transport
                .SendAsync("/api/collections", options, cancellationToken)
                .ConfigureAwait(false);

            if (
                response.ValueKind != JsonValueKind.Object
                || !response.TryGetProperty("items", out var itemsElement)
                || itemsElement.ValueKind != JsonValueKind.Array
            )
            {
                throw new InvalidOperationException(
                    "Unexpected PocketBase response while listing collections."
                );
            }

            var countOnPage = 0;

            foreach (var item in itemsElement.EnumerateArray())
            {
                countOnPage++;
                var collection = ParseObject(item, "read collections");
                collections[GetRequiredString(collection, "name")] = collection;
            }

            if (countOnPage < PageSize)
                break;

            page++;
        }

        return collections;
    }

    private async Task<JsonObject> PostCollectionAsync(
        JsonObject payload,
        CancellationToken cancellationToken
    )
    {
        var response = await _transport
            .SendAsync(
                "/api/collections",
                new SendOptions { Method = HttpMethod.Post, Body = payload },
                cancellationToken
            )
            .ConfigureAwait(false);

        return ParseObject(response, "create collection");
    }

    private async Task PatchCollectionAsync(
        string collectionId,
        JsonObject payload,
        CancellationToken cancellationToken
    )
    {
        var response = await _transport
            .SendAsync(
                $"/api/collections/{Uri.EscapeDataString(collectionId)}",
                new SendOptions { Method = HttpMethod.Patch, Body = payload },
                cancellationToken
            )
            .ConfigureAwait(false);

        _ = ParseObject(response, "update collection");
    }

    private static JsonObject ParseObject(JsonElement element, string action)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException(
                $"Unexpected PocketBase response while trying to {action}."
            );
        }

        return JsonNode.Parse(element.GetRawText()) as JsonObject
            ?? throw new InvalidOperationException(
                $"Unexpected PocketBase response while trying to {action}."
            );
    }

    private static string GetRequiredString(JsonObject collection, string propertyName)
    {
        if (!collection.TryGetPropertyValue(propertyName, out var node))
        {
            throw new InvalidOperationException(
                $"PocketBase collection is missing required property '{propertyName}'."
            );
        }

        var value = GetNullableString(node);

        if (string.IsNullOrEmpty(value))
        {
            throw new InvalidOperationException(
                $"PocketBase collection has an empty '{propertyName}' property."
            );
        }

        return value;
    }

    private static string? GetNullableString(JsonNode? node)
    {
        if (node is null || node.GetValueKind() == JsonValueKind.Null)
            return null;

        if (node is JsonValue value && value.TryGetValue<string>(out var text))
            return text;

        return node.ToJsonString();
    }

    private static string[] ReadStringArray(JsonArray array)
    {
        var result = new List<string>(array.Count);

        foreach (var item in array)
        {
            var value = GetNullableString(item);

            if (value is not null)
                result.Add(value);
        }

        return result.ToArray();
    }

    private static JsonNode? ToNullableJsonValue(string? value) =>
        value is null ? null : JsonValue.Create(value);

    private static string FormatStringArray(IEnumerable<string> values) =>
        "[" + string.Join(", ", values.Select(value => $"\"{value}\"")) + "]";
}
