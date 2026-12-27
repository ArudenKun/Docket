using Docket.Core.PocketBase;
using Docket.Core.PocketBase.Models;
using Microsoft.Extensions.Logging;
using PocketBase.SDK.Abstractions;
using Volo.Abp.DependencyInjection;

namespace Docket.Authentication;

public sealed class AuthService : ISingletonDependency
{
    private readonly IPocketBaseClient _pocketBaseClient;
    private readonly ILogger<AuthService> _logger;

    public AuthService(IPocketBaseClient pocketBaseClient, ILogger<AuthService> logger)
    {
        _pocketBaseClient = pocketBaseClient;
        _logger = logger;
    }

    public async Task<AuthResult> SignInAsync(
        AuthPrincipalKind kind,
        string email,
        string password,
        CancellationToken cancellationToken = default
    )
    {
        var normalizedEmail = email.Trim();
        var normalizedPassword = kind == AuthPrincipalKind.SuperUser ? password.Trim() : password;

        try
        {
            if (kind == AuthPrincipalKind.SuperUser)
            {
                await _pocketBaseClient.SuperUsers.AuthWithPasswordAsync(
                    normalizedEmail,
                    normalizedPassword,
                    cancellationToken: cancellationToken
                );
            }
            else
            {
                await _pocketBaseClient.Users.AuthWithPasswordAsync(
                    normalizedEmail,
                    normalizedPassword,
                    cancellationToken: cancellationToken
                );
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (PocketBaseException exception)
        {
            var reason = MapFailureReason(exception.Status);
            _logger.LogWarning(
                exception,
                "Sign in failed for {PrincipalKind} with status {Status}",
                kind,
                exception.Status
            );
            return AuthResult.Failed(reason);
        }

        if (GetCurrentSession() is { } session)
            return AuthResult.Success(session);

        _logger.LogError(
            "Sign in for {PrincipalKind} succeeded without establishing a session",
            kind
        );
        return AuthResult.Failed(AuthFailureReason.Unknown);
    }

    public AuthSession? GetCurrentSession()
    {
        var authStore = _pocketBaseClient.AuthStore;
        if (authStore.Record is not { } record)
            return null;

        var user = record.ToModel<PocketBaseUser>();
        var kind = authStore.IsSuperuser ? AuthPrincipalKind.SuperUser : AuthPrincipalKind.User;

        return new AuthSession(
            kind,
            user.Id,
            user.Name,
            user.Email,
            _pocketBaseClient.Files.GetURL(record, user.Avatar)
        );
    }

    public void SignOut() => ClearSession();

    public AuthSessionState GetSessionState()
    {
        var authStore = _pocketBaseClient.AuthStore;
        return new AuthSessionState(authStore.Token, authStore.Record);
    }

    public IDisposable OnSessionChanged(Action<string, RecordModel?> listener)
    {
        ArgumentNullException.ThrowIfNull(listener);

        return _pocketBaseClient.AuthStore.OnChange((token, record) => listener(token, record));
    }

    public async Task<string> RefreshSessionAsync(
        AuthPrincipalKind kind,
        CancellationToken cancellationToken = default
    )
    {
        return kind switch
        {
            AuthPrincipalKind.SuperUser => (
                await _pocketBaseClient.SuperUsers.AuthRefreshAsync(
                    cancellationToken: cancellationToken
                )
            ).Token,
            AuthPrincipalKind.User => (
                await _pocketBaseClient.Users.AuthRefreshAsync(cancellationToken: cancellationToken)
            ).Token,
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        };
    }

    public void RestoreSession(string token, RecordModel? record)
    {
        if (record is not null)
            _pocketBaseClient.AuthStore.Save(token, record);
    }

    public void ClearSession()
    {
        var authStore = _pocketBaseClient.AuthStore;
        if (authStore.Token.Length == 0 && authStore.Record is null)
            return;

        authStore.Clear();
    }

    private static AuthFailureReason MapFailureReason(int status) =>
        status switch
        {
            400 or 401 or 403 => AuthFailureReason.InvalidCredentials,
            0 or 502 or 503 or 504 => AuthFailureReason.ServerUnavailable,
            _ => AuthFailureReason.Unknown,
        };
}
