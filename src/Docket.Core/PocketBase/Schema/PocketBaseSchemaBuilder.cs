using System.Reflection;
using System.Text;
using System.Text.Json.Serialization;
using Docket.Core.PocketBase.Models;

namespace Docket.Core.PocketBase.Schema;

public static class PocketBaseSchemaBuilder
{
    private static readonly HashSet<string> CommonSystemFieldNames =
    [
        "id",
        "collectionId",
        "collectionName",
        "created",
        "updated",
    ];

    private static readonly HashSet<string> AuthSystemFieldNames =
    [
        "email",
        "password",
        "tokenKey",
        "emailVisibility",
        "verified",
    ];

    public static IReadOnlyList<PocketBaseCollectionSchema> DiscoverModels(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);

        var schemas = new List<PocketBaseCollectionSchema>();

        foreach (
            var type in GetLoadableTypes(assembly)
                .Where(IsAttributedModel)
                .OrderBy(type => type.FullName, StringComparer.Ordinal)
        )
        {
            schemas.Add(BuildCollection(type));
        }

        var duplicate = schemas
            .GroupBy(schema => schema.Name, StringComparer.Ordinal)
            .FirstOrDefault(group => group.Count() > 1);

        if (duplicate is not null)
        {
            throw new InvalidOperationException(
                $"Multiple models declare PocketBase collection '{duplicate.Key}': "
                    + string.Join(", ", duplicate.Select(schema => schema.ModelType.FullName))
            );
        }

        return schemas;
    }

    public static PocketBaseCollectionSchema BuildCollection(Type modelType)
    {
        ArgumentNullException.ThrowIfNull(modelType);

        if (!typeof(PocketBaseModel).IsAssignableFrom(modelType))
        {
            throw new InvalidOperationException(
                $"Model '{modelType.FullName}' must derive from {nameof(PocketBaseModel)}."
            );
        }

        if (!modelType.IsClass || modelType.IsAbstract)
        {
            throw new InvalidOperationException(
                $"Model '{modelType.FullName}' must be a concrete class."
            );
        }

        var attribute =
            modelType.GetCustomAttribute<PocketBaseCollectionAttribute>(inherit: false)
            ?? throw new InvalidOperationException(
                $"Model '{modelType.FullName}' is missing [{nameof(PocketBaseCollectionAttribute)}]."
            );

        var attributeData = modelType
            .GetCustomAttributesData()
            .FirstOrDefault(data =>
                data.AttributeType == typeof(PocketBaseCollectionAttribute)
            );
        var namedArguments =
            attributeData?.NamedArguments.Select(argument => argument.MemberName).ToHashSet()
            ?? [];

        PocketBaseRuleSetting Rule(string memberName, string? value) =>
            namedArguments.Contains(memberName)
                ? PocketBaseRuleSetting.Set(value)
                : PocketBaseRuleSetting.Unset;

        var passwordAuthEnabled = namedArguments.Contains(
            nameof(PocketBaseCollectionAttribute.PasswordAuthEnabled)
        )
            ? attribute.PasswordAuthEnabled
            : (bool?)null;

        IReadOnlyList<string>? identityFields = namedArguments.Contains(
            nameof(PocketBaseCollectionAttribute.IdentityFields)
        )
            ? (attribute.IdentityFields ?? []).ToArray()
            : null;

        var auth = new PocketBaseAuthSettings(passwordAuthEnabled, identityFields);

        if (string.IsNullOrWhiteSpace(attribute.Name))
        {
            throw new InvalidOperationException(
                $"Model '{modelType.FullName}' declares an empty collection name."
            );
        }

        if (attribute.Type != PocketBaseCollectionType.Auth)
        {
            if (
                namedArguments.Contains(nameof(PocketBaseCollectionAttribute.AuthRule))
                || namedArguments.Contains(nameof(PocketBaseCollectionAttribute.ManageRule))
                || auth.IsConfigured
            )
            {
                throw new InvalidOperationException(
                    $"Model '{modelType.FullName}' configures auth options on a non-auth collection."
                );
            }
        }
        else if (identityFields is { Count: 0 })
        {
            throw new InvalidOperationException(
                $"Model '{modelType.FullName}' must configure at least one identity field."
            );
        }

        var viewQuery = attribute.ViewQuery;

        if (attribute.Type == PocketBaseCollectionType.View)
        {
            if (string.IsNullOrWhiteSpace(viewQuery))
            {
                throw new InvalidOperationException(
                    $"View collection '{attribute.Name}' must configure {nameof(PocketBaseCollectionAttribute.ViewQuery)}."
                );
            }
        }
        else if (!string.IsNullOrWhiteSpace(viewQuery))
        {
            throw new InvalidOperationException(
                $"Model '{modelType.FullName}' configures {nameof(PocketBaseCollectionAttribute.ViewQuery)} on a non-view collection."
            );
        }

        var fields = BuildFields(modelType, attribute.Type);

        if (attribute.Type == PocketBaseCollectionType.View && fields.Count > 0)
        {
            throw new InvalidOperationException(
                $"View collection '{attribute.Name}' cannot declare fields."
            );
        }

        return new PocketBaseCollectionSchema
        {
            Name = attribute.Name,
            ModelType = modelType,
            Type = attribute.Type,
            ListRule = Rule(nameof(PocketBaseCollectionAttribute.ListRule), attribute.ListRule),
            ViewRule = Rule(nameof(PocketBaseCollectionAttribute.ViewRule), attribute.ViewRule),
            CreateRule = Rule(
                nameof(PocketBaseCollectionAttribute.CreateRule),
                attribute.CreateRule
            ),
            UpdateRule = Rule(
                nameof(PocketBaseCollectionAttribute.UpdateRule),
                attribute.UpdateRule
            ),
            DeleteRule = Rule(
                nameof(PocketBaseCollectionAttribute.DeleteRule),
                attribute.DeleteRule
            ),
            AuthRule = Rule(nameof(PocketBaseCollectionAttribute.AuthRule), attribute.AuthRule),
            ManageRule = Rule(
                nameof(PocketBaseCollectionAttribute.ManageRule),
                attribute.ManageRule
            ),
            Auth = auth,
            ViewQuery = viewQuery,
            Fields = fields,
        };
    }

    private static List<PocketBaseFieldSchema> BuildFields(
        Type modelType,
        PocketBaseCollectionType collectionType
    )
    {
        var fields = new List<PocketBaseFieldSchema>();
        var names = new HashSet<string>(StringComparer.Ordinal);

        var properties = modelType
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property =>
                property.GetIndexParameters().Length == 0
                && property.GetMethod is { IsStatic: false }
                && property.DeclaringType != typeof(PocketBaseModel)
                && !property.IsDefined(typeof(JsonIgnoreAttribute), inherit: true)
            )
            .OrderBy(property => property.MetadataToken);

        foreach (var property in properties)
        {
            var fieldAttribute = ResolveFieldAttribute(modelType, property);
            var fieldName = ResolveFieldName(modelType, property, fieldAttribute);

            if (IsSystemFieldName(collectionType, fieldName))
                continue;

            if (!names.Add(fieldName))
            {
                throw new InvalidOperationException(
                    $"Model '{modelType.FullName}' declares duplicate field '{fieldName}'."
                );
            }

            fields.Add(BuildField(modelType, property, fieldName, fieldAttribute));
        }

        return fields;
    }

    private static PocketBaseFieldAttribute? ResolveFieldAttribute(
        Type modelType,
        PropertyInfo property
    )
    {
        var attributes = property
            .GetCustomAttributes(typeof(PocketBaseFieldAttribute), inherit: true)
            .Cast<PocketBaseFieldAttribute>()
            .ToArray();

        if (attributes.Length > 1)
        {
            throw new InvalidOperationException(
                $"Model '{modelType.FullName}' property '{property.Name}' has multiple PocketBase field attributes."
            );
        }

        return attributes.FirstOrDefault();
    }

    private static string ResolveFieldName(
        Type modelType,
        PropertyInfo property,
        PocketBaseFieldAttribute? fieldAttribute
    )
    {
        if (fieldAttribute?.Name is not null)
        {
            if (string.IsNullOrWhiteSpace(fieldAttribute.Name))
            {
                throw new InvalidOperationException(
                    $"Model '{modelType.FullName}' property '{property.Name}' has an empty field name."
                );
            }

            return fieldAttribute.Name;
        }

        var jsonName = property.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name;
        var name = !string.IsNullOrWhiteSpace(jsonName)
            ? jsonName
            : ToSnakeCase(property.Name);

        if (string.IsNullOrWhiteSpace(name) || name.Any(char.IsWhiteSpace))
        {
            throw new InvalidOperationException(
                $"Model '{modelType.FullName}' property '{property.Name}' resolves to an invalid field name '{name}'."
            );
        }

        return name;
    }

    private static PocketBaseFieldSchema BuildField(
        Type modelType,
        PropertyInfo property,
        string fieldName,
        PocketBaseFieldAttribute? attribute
    )
    {
        if (attribute is null)
        {
            return InferField(modelType, property, fieldName);
        }

        return attribute switch
        {
            PocketBaseTextAttribute text => BuildTextField(modelType, property, fieldName, text),
            PocketBaseNumberAttribute number => BuildNumberField(
                modelType,
                property,
                fieldName,
                number
            ),
            PocketBaseBoolAttribute boolean => BuildBoolField(
                modelType,
                property,
                fieldName,
                boolean
            ),
            PocketBaseDateAttribute date => BuildDateField(modelType, property, fieldName, date),
            PocketBaseJsonAttribute json => BuildJsonField(modelType, property, fieldName, json),
            PocketBaseSelectAttribute select => BuildSelectField(
                modelType,
                property,
                fieldName,
                select
            ),
            PocketBaseRelationAttribute relation => BuildRelationField(
                modelType,
                property,
                fieldName,
                relation
            ),
            PocketBaseFileAttribute file => BuildFileField(modelType, property, fieldName, file),
            _ => throw new InvalidOperationException(
                $"Model '{modelType.FullName}' property '{property.Name}' uses unsupported field attribute '{attribute.GetType().Name}'."
            ),
        };
    }

    private static PocketBaseFieldSchema InferField(
        Type modelType,
        PropertyInfo property,
        string fieldName
    )
    {
        var propertyType = property.PropertyType;
        var underlying = Nullable.GetUnderlyingType(propertyType) ?? propertyType;

        if (propertyType == typeof(string))
        {
            return new PocketBaseTextFieldSchema { Name = fieldName };
        }

        if (underlying == typeof(bool))
        {
            return new PocketBaseBoolFieldSchema { Name = fieldName };
        }

        if (IsNumericType(underlying))
        {
            return new PocketBaseNumberFieldSchema
            {
                Name = fieldName,
                OnlyInt = IsIntegralType(underlying),
            };
        }

        if (IsDateType(underlying))
        {
            return new PocketBaseDateFieldSchema { Name = fieldName };
        }

        if (IsStringCollection(propertyType))
        {
            return new PocketBaseJsonFieldSchema { Name = fieldName };
        }

        throw new InvalidOperationException(
            $"Model '{modelType.FullName}' property '{property.Name}' has unsupported type '{propertyType.Name}'. "
                + "Annotate it with a PocketBase field attribute or use a supported property type."
        );
    }

    private static PocketBaseTextFieldSchema BuildTextField(
        Type modelType,
        PropertyInfo property,
        string fieldName,
        PocketBaseTextAttribute attribute
    )
    {
        EnsureClrType(
            modelType,
            property,
            attribute,
            property.PropertyType == typeof(string),
            "a string"
        );

        if (attribute.Min < 0 || attribute.Max < 0)
        {
            throw new InvalidOperationException(
                $"Model '{modelType.FullName}' property '{property.Name}' has a negative text length limit."
            );
        }

        if (attribute.Min > 0 && attribute.Max > 0 && attribute.Min > attribute.Max)
        {
            throw new InvalidOperationException(
                $"Model '{modelType.FullName}' property '{property.Name}' has Min greater than Max."
            );
        }

        return new PocketBaseTextFieldSchema
        {
            Name = fieldName,
            Required = attribute.Required,
            Hidden = attribute.Hidden,
            Presentable = attribute.Presentable,
            Min = attribute.Min,
            Max = attribute.Max,
            Pattern = attribute.Pattern ?? string.Empty,
        };
    }

    private static PocketBaseNumberFieldSchema BuildNumberField(
        Type modelType,
        PropertyInfo property,
        string fieldName,
        PocketBaseNumberAttribute attribute
    )
    {
        var underlying = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
        EnsureClrType(
            modelType,
            property,
            attribute,
            IsNumericType(underlying),
            "a numeric type"
        );

        double? min = double.IsNaN(attribute.Min) ? null : attribute.Min;
        double? max = double.IsNaN(attribute.Max) ? null : attribute.Max;

        if (min is not null && max is not null && min > max)
        {
            throw new InvalidOperationException(
                $"Model '{modelType.FullName}' property '{property.Name}' has Min greater than Max."
            );
        }

        return new PocketBaseNumberFieldSchema
        {
            Name = fieldName,
            Required = attribute.Required,
            Hidden = attribute.Hidden,
            Presentable = attribute.Presentable,
            Min = min,
            Max = max,
            OnlyInt = attribute.OnlyInt,
        };
    }

    private static PocketBaseBoolFieldSchema BuildBoolField(
        Type modelType,
        PropertyInfo property,
        string fieldName,
        PocketBaseBoolAttribute attribute
    )
    {
        var underlying = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
        EnsureClrType(
            modelType,
            property,
            attribute,
            underlying == typeof(bool),
            "a bool"
        );

        return new PocketBaseBoolFieldSchema
        {
            Name = fieldName,
            Required = attribute.Required,
            Hidden = attribute.Hidden,
            Presentable = attribute.Presentable,
        };
    }

    private static PocketBaseDateFieldSchema BuildDateField(
        Type modelType,
        PropertyInfo property,
        string fieldName,
        PocketBaseDateAttribute attribute
    )
    {
        var underlying = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
        EnsureClrType(
            modelType,
            property,
            attribute,
            IsDateType(underlying),
            "a DateTime, DateTimeOffset or DateOnly"
        );

        return new PocketBaseDateFieldSchema
        {
            Name = fieldName,
            Required = attribute.Required,
            Hidden = attribute.Hidden,
            Presentable = attribute.Presentable,
            Min = string.IsNullOrWhiteSpace(attribute.Min) ? null : attribute.Min,
            Max = string.IsNullOrWhiteSpace(attribute.Max) ? null : attribute.Max,
        };
    }

    private static PocketBaseJsonFieldSchema BuildJsonField(
        Type modelType,
        PropertyInfo property,
        string fieldName,
        PocketBaseJsonAttribute attribute
    )
    {
        if (attribute.MaxSize < 0)
        {
            throw new InvalidOperationException(
                $"Model '{modelType.FullName}' property '{property.Name}' has a negative JSON size limit."
            );
        }

        return new PocketBaseJsonFieldSchema
        {
            Name = fieldName,
            Required = attribute.Required,
            Hidden = attribute.Hidden,
            Presentable = attribute.Presentable,
            MaxSize = attribute.MaxSize,
        };
    }

    private static PocketBaseSelectFieldSchema BuildSelectField(
        Type modelType,
        PropertyInfo property,
        string fieldName,
        PocketBaseSelectAttribute attribute
    )
    {
        EnsureClrType(
            modelType,
            property,
            attribute,
            IsStringOrStringCollection(property.PropertyType),
            "a string or string collection"
        );

        if (attribute.Values is null || attribute.Values.Length == 0)
        {
            throw new InvalidOperationException(
                $"Model '{modelType.FullName}' property '{property.Name}' must configure at least one select value."
            );
        }

        if (attribute.Values.Any(string.IsNullOrWhiteSpace))
        {
            throw new InvalidOperationException(
                $"Model '{modelType.FullName}' property '{property.Name}' has an empty select value."
            );
        }

        if (attribute.Values.Distinct(StringComparer.Ordinal).Count() != attribute.Values.Length)
        {
            throw new InvalidOperationException(
                $"Model '{modelType.FullName}' property '{property.Name}' has duplicate select values."
            );
        }

        if (attribute.MaxSelect < 1)
        {
            throw new InvalidOperationException(
                $"Model '{modelType.FullName}' property '{property.Name}' must have MaxSelect of at least 1."
            );
        }

        return new PocketBaseSelectFieldSchema
        {
            Name = fieldName,
            Required = attribute.Required,
            Hidden = attribute.Hidden,
            Presentable = attribute.Presentable,
            Values = attribute.Values.ToArray(),
            MaxSelect = attribute.MaxSelect,
        };
    }

    private static PocketBaseRelationFieldSchema BuildRelationField(
        Type modelType,
        PropertyInfo property,
        string fieldName,
        PocketBaseRelationAttribute attribute
    )
    {
        EnsureClrType(
            modelType,
            property,
            attribute,
            IsStringOrStringCollection(property.PropertyType),
            "a string or string collection"
        );

        if (attribute.MaxSelect < 1)
        {
            throw new InvalidOperationException(
                $"Model '{modelType.FullName}' property '{property.Name}' must have MaxSelect of at least 1."
            );
        }

        return new PocketBaseRelationFieldSchema
        {
            Name = fieldName,
            Required = attribute.Required,
            Hidden = attribute.Hidden,
            Presentable = attribute.Presentable,
            TargetCollection = attribute.TargetCollection,
            MaxSelect = attribute.MaxSelect,
            CascadeDelete = attribute.CascadeDelete,
        };
    }

    private static PocketBaseFileFieldSchema BuildFileField(
        Type modelType,
        PropertyInfo property,
        string fieldName,
        PocketBaseFileAttribute attribute
    )
    {
        EnsureClrType(
            modelType,
            property,
            attribute,
            IsStringOrStringCollection(property.PropertyType),
            "a string or string collection"
        );

        if (attribute.MaxSelect < 1)
        {
            throw new InvalidOperationException(
                $"Model '{modelType.FullName}' property '{property.Name}' must have MaxSelect of at least 1."
            );
        }

        if (attribute.MaxSize < 0)
        {
            throw new InvalidOperationException(
                $"Model '{modelType.FullName}' property '{property.Name}' has a negative file size limit."
            );
        }

        return new PocketBaseFileFieldSchema
        {
            Name = fieldName,
            Required = attribute.Required,
            Hidden = attribute.Hidden,
            Presentable = attribute.Presentable,
            MaxSelect = attribute.MaxSelect,
            MaxSize = attribute.MaxSize,
            MimeTypes = (attribute.MimeTypes ?? []).ToArray(),
            Thumbs = (attribute.Thumbs ?? []).ToArray(),
            Protected = attribute.Protected,
        };
    }

    private static void EnsureClrType(
        Type modelType,
        PropertyInfo property,
        PocketBaseFieldAttribute attribute,
        bool isValid,
        string expected
    )
    {
        if (isValid)
            return;

        throw new InvalidOperationException(
            $"Model '{modelType.FullName}' property '{property.Name}' uses [{attribute.GetType().Name}] "
                + $"but has type '{property.PropertyType.Name}'; expected {expected}."
        );
    }

    private static bool IsAttributedModel(Type type) =>
        type is { IsClass: true, IsAbstract: false }
        && typeof(PocketBaseModel).IsAssignableFrom(type)
        && type.IsDefined(typeof(PocketBaseCollectionAttribute), inherit: false);

    private static bool IsSystemFieldName(
        PocketBaseCollectionType collectionType,
        string fieldName
    ) =>
        CommonSystemFieldNames.Contains(fieldName)
        || (
            collectionType == PocketBaseCollectionType.Auth
            && AuthSystemFieldNames.Contains(fieldName)
        );

    private static bool IsStringCollection(Type type) =>
        type != typeof(string) && typeof(IEnumerable<string>).IsAssignableFrom(type);

    private static bool IsStringOrStringCollection(Type type) =>
        type == typeof(string) || IsStringCollection(type);

    private static bool IsNumericType(Type type) =>
        IsIntegralType(type) || type == typeof(float) || type == typeof(double) || type == typeof(decimal);

    private static bool IsIntegralType(Type type) =>
        type == typeof(sbyte)
        || type == typeof(byte)
        || type == typeof(short)
        || type == typeof(ushort)
        || type == typeof(int)
        || type == typeof(uint)
        || type == typeof(long)
        || type == typeof(ulong);

    private static bool IsDateType(Type type) =>
        type == typeof(DateTime) || type == typeof(DateTimeOffset) || type == typeof(DateOnly);

    private static string ToSnakeCase(string name)
    {
        if (string.IsNullOrEmpty(name))
            return name;

        var builder = new StringBuilder(name.Length + 8);

        for (var index = 0; index < name.Length; index++)
        {
            var character = name[index];

            if (char.IsUpper(character))
            {
                if (index > 0)
                {
                    var previous = name[index - 1];
                    var nextIsLower =
                        index + 1 < name.Length && char.IsLower(name[index + 1]);

                    if (
                        char.IsLower(previous)
                        || char.IsDigit(previous)
                        || (char.IsUpper(previous) && nextIsLower)
                    )
                    {
                        builder.Append('_');
                    }
                }

                builder.Append(char.ToLowerInvariant(character));
            }
            else
            {
                builder.Append(character);
            }
        }

        return builder.ToString();
    }

    private static IEnumerable<Type> GetLoadableTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException exception)
        {
            return exception.Types.Where(type => type is not null)!;
        }
    }
}
