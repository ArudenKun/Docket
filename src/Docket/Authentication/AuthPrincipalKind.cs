namespace Docket.Authentication;

public enum AuthPrincipalKind
{
    Admin,
    User,
}

public static class AuthPrincipalKindExtensions
{
    public const string AdminKey = "admin";
    public const string UserKey = "user";

    public static string ToKey(this AuthPrincipalKind kind) =>
        kind switch
        {
            AuthPrincipalKind.Admin => AdminKey,
            AuthPrincipalKind.User => UserKey,
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        };

    public static AuthPrincipalKind? FromKey(string? key) =>
        key switch
        {
            AdminKey => AuthPrincipalKind.Admin,
            UserKey => AuthPrincipalKind.User,
            _ => null,
        };
}
