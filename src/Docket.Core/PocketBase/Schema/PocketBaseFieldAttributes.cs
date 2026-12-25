namespace Docket.Core.PocketBase.Schema;

[AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = true)]
public abstract class PocketBaseFieldAttribute : Attribute
{
    public string? Name { get; set; }

    public bool Required { get; set; }

    public bool Hidden { get; set; }

    public bool Presentable { get; set; }
}

[AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = true)]
public sealed class PocketBaseTextAttribute : PocketBaseFieldAttribute
{
    public int Min { get; set; }

    public int Max { get; set; }

    public string Pattern { get; set; } = string.Empty;
}

[AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = true)]
public sealed class PocketBaseNumberAttribute : PocketBaseFieldAttribute
{
    public double Min { get; set; } = double.NaN;

    public double Max { get; set; } = double.NaN;

    public bool OnlyInt { get; set; }
}

[AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = true)]
public sealed class PocketBaseBoolAttribute : PocketBaseFieldAttribute { }

[AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = true)]
public sealed class PocketBaseDateAttribute : PocketBaseFieldAttribute
{
    public string? Min { get; set; }

    public string? Max { get; set; }
}

[AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = true)]
public sealed class PocketBaseJsonAttribute : PocketBaseFieldAttribute
{
    public int MaxSize { get; set; }
}

[AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = true)]
public sealed class PocketBaseSelectAttribute : PocketBaseFieldAttribute
{
    public string[] Values { get; set; } = [];

    public int MaxSelect { get; set; } = 1;
}

[AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = true)]
public sealed class PocketBaseRelationAttribute : PocketBaseFieldAttribute
{
    public PocketBaseRelationAttribute(string targetCollection)
    {
        if (string.IsNullOrWhiteSpace(targetCollection))
            throw new ArgumentException(
                "Relation target collection cannot be empty.",
                nameof(targetCollection)
            );

        TargetCollection = targetCollection;
    }

    public string TargetCollection { get; }

    public int MaxSelect { get; set; } = 1;

    public bool CascadeDelete { get; set; }
}

[AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = true)]
public sealed class PocketBaseFileAttribute : PocketBaseFieldAttribute
{
    public int MaxSelect { get; set; } = 1;

    public int MaxSize { get; set; }

    public string[] MimeTypes { get; set; } = [];

    public string[] Thumbs { get; set; } = [];

    public bool Protected { get; set; }
}
