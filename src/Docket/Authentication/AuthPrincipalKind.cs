namespace Docket.Authentication;

public enum AuthPrincipalKind
{
    SuperUser,
    User,
}

public static class AuthPrincipalKindExtensions
{
    public const string SuperUserKey = "superuser";
    public const string UserKey = "user";

    public static string ToKey(this AuthPrincipalKind kind) =>
        kind switch
        {
            AuthPrincipalKind.SuperUser => SuperUserKey,
            AuthPrincipalKind.User => UserKey,
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        };

    public static AuthPrincipalKind? FromKey(string? key) =>
        key switch
        {
            SuperUserKey => AuthPrincipalKind.SuperUser,
            UserKey => AuthPrincipalKind.User,
            _ => null,
        };
}
