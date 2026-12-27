namespace Docket.Authentication;

public enum AuthFailureReason
{
    InvalidCredentials,
    ServerUnavailable,
    Unknown,
}

public sealed record AuthResult(AuthSession? Session, AuthFailureReason? Failure)
{
    public bool IsSuccess => Session is not null;

    public static AuthResult Success(AuthSession session) => new(session, null);

    public static AuthResult Failed(AuthFailureReason reason) => new(null, reason);
}
