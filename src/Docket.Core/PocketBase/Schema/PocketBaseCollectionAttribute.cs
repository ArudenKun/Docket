namespace Docket.Core.PocketBase.Schema;

public enum PocketBaseCollectionType
{
    Base,
    Auth,
    View,
}

[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class PocketBaseCollectionAttribute : Attribute
{
    public PocketBaseCollectionAttribute(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Collection name cannot be empty.", nameof(name));

        Name = name;
    }

    public string Name { get; }

    public PocketBaseCollectionType Type { get; set; } = PocketBaseCollectionType.Base;

    public string? ListRule { get; set; }

    public string? ViewRule { get; set; }

    public string? CreateRule { get; set; }

    public string? UpdateRule { get; set; }

    public string? DeleteRule { get; set; }

    public string? AuthRule { get; set; }

    public string? ManageRule { get; set; }

    public bool PasswordAuthEnabled { get; set; } = true;

    public string[]? IdentityFields { get; set; }

    public string? ViewQuery { get; set; }
}
