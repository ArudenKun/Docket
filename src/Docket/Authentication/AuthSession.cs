namespace Docket.Authentication;

public sealed record AuthSession(
    AuthPrincipalKind Kind,
    string UserId,
    string Name,
    string Email,
    string AvatarUrl
);
