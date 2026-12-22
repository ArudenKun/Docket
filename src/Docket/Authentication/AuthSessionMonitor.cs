using AsyncAwaitBestPractices;
using Avalonia.Threading;
using FluentResults;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PocketBaseSharp;
using PocketBaseSharp.Models;

namespace Docket.Authentication;

public sealed class AuthSessionMonitor : IHostedService, IDisposable
{
    private readonly PocketBase _pocketBase;
    private readonly UserActivityMonitor _activityMonitor;
    private readonly AuthNavigationService _navigationService;
    private readonly AuthSessionOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<AuthSessionMonitor> _logger;
    private readonly SemaphoreSlim _sessionGate = new(1, 1);
    private readonly Lock _stateLock = new();
    private readonly CancellationTokenSource _shutdownCts = new();

    private Task? _loopTask;
    private int _started;
    private int _disposed;

    private string? _token;
    private AuthPrincipalKind? _principalKind;
    private DateTimeOffset? _expiresAt;
    private bool _authenticated;
    private int _consecutiveRefreshFailures;
    private DateTimeOffset _nextRefreshAttemptAt = DateTimeOffset.MinValue;

    public AuthSessionMonitor(
        PocketBase pocketBase,
        UserActivityMonitor activityMonitor,
        AuthNavigationService navigationService,
        IOptions<AuthSessionOptions> options,
        TimeProvider timeProvider,
        ILogger<AuthSessionMonitor> logger
    )
    {
        _pocketBase = pocketBase;
        _activityMonitor = activityMonitor;
        _navigationService = navigationService;
        _options = options.Value;
        _timeProvider = timeProvider;
        _logger = logger;

        // Seed state before the UI starts navigating so persisted sessions are recognized
        // even if the Avalonia window loads before StartAsync runs.
        UpdateState(_pocketBase.AuthStore.Token, _pocketBase.AuthStore.Model);
    }

    public bool IsAuthenticated
    {
        get
        {
            lock (_stateLock)
            {
                return _authenticated
                    && _principalKind is not null
                    && _expiresAt is { } expiresAt
                    && expiresAt > _timeProvider.GetUtcNow();
            }
        }
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _started, 1) != 0)
            return Task.CompletedTask;

        _pocketBase.AuthStore.OnChange += OnAuthStoreChanged;
        UpdateState(_pocketBase.AuthStore.Token, _pocketBase.AuthStore.Model);
        _loopTask = RunLoopAsync(_shutdownCts.Token);
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _started, 0) == 0)
            return;

        _pocketBase.AuthStore.OnChange -= OnAuthStoreChanged;
        await _shutdownCts.CancelAsync();

        if (_loopTask is not { } loopTask)
            return;

        try
        {
            await loopTask.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException) { }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Authentication session monitor stopped with an error");
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        _pocketBase.AuthStore.OnChange -= OnAuthStoreChanged;
        _shutdownCts.Cancel();
        _shutdownCts.Dispose();
        _sessionGate.Dispose();
    }

    private void OnAuthStoreChanged(object? sender, AuthStoreEvent e)
    {
        UpdateState(e.Token, e.Model);
    }

    private void UpdateState(string? token, IBaseModel? model)
    {
        bool wasAuthenticated;
        bool isAuthenticated;

        lock (_stateLock)
        {
            wasAuthenticated = _authenticated;
            _token = token;
            _principalKind = GetPrincipalKind(model);

            DateTimeOffset? expiresAt = null;
            if (
                _principalKind is not null
                && AuthTokenHelper.TryGetExpiry(token, out var parsedExpiry)
                && parsedExpiry > _timeProvider.GetUtcNow()
            )
            {
                expiresAt = parsedExpiry;
            }

            _expiresAt = expiresAt;
            _authenticated = expiresAt is not null;
            isAuthenticated = _authenticated;

            if (isAuthenticated)
            {
                _consecutiveRefreshFailures = 0;
                _nextRefreshAttemptAt = DateTimeOffset.MinValue;
            }
        }

        if (!wasAuthenticated && isAuthenticated)
        {
            _activityMonitor.Touch();
        }
        else if (wasAuthenticated && !isAuthenticated)
        {
            RedirectAfterExternalLogout();
        }
    }

    private void RedirectAfterExternalLogout()
    {
        if (Volatile.Read(ref _disposed) != 0)
            return;

        _navigationService
            .NavigateToLoginAsync()
            .SafeFireAndForget(exception =>
                _logger.LogError(exception, "Failed to redirect to the login view after logout")
            );
    }

    private async Task RunLoopAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(_options.CheckInterval, _timeProvider);

        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                try
                {
                    await EvaluateAsync(cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    _logger.LogError(exception, "Authentication session check failed");
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
    }

    private async Task EvaluateAsync(CancellationToken cancellationToken)
    {
        await _sessionGate.WaitAsync(cancellationToken);
        try
        {
            SessionSnapshot snapshot;
            lock (_stateLock)
            {
                snapshot = new SessionSnapshot(
                    _token,
                    _principalKind,
                    _expiresAt,
                    _nextRefreshAttemptAt
                );
            }

            var now = _timeProvider.GetUtcNow();
            var tokenValid =
                snapshot.Token is not null
                && snapshot.Kind is not null
                && snapshot.ExpiresAt is { } expiry
                && expiry > now;

            if (!tokenValid)
            {
                if (snapshot.WasAuthenticated)
                {
                    _logger.LogInformation(
                        "Authentication token is no longer valid; returning to the login view"
                    );
                    await EndSessionAsync(
                        "Your session has expired. Please sign in again.",
                        cancellationToken
                    );
                }

                return;
            }

            var idleDuration = now - _activityMonitor.LastActivityAt;
            if (idleDuration >= _options.IdleTimeout)
            {
                _logger.LogInformation(
                    "User has been idle for {IdleDuration}; signing out",
                    idleDuration
                );
                await EndSessionAsync("You were signed out due to inactivity.", cancellationToken);
                return;
            }

            var expiresAt = snapshot.ExpiresAt!.Value;
            var hasRecentActivity =
                now - _activityMonitor.LastActivityAt <= _options.ActivityWindow;
            var refreshDue = expiresAt - now <= _options.RefreshWindow;
            var refreshAllowed = now >= snapshot.NextRefreshAttemptAt;

            if (
                refreshDue
                && hasRecentActivity
                && refreshAllowed
                && snapshot.Kind is { } principalKind
            )
            {
                await RefreshAsync(principalKind, cancellationToken);
            }
        }
        finally
        {
            _sessionGate.Release();
        }
    }

    private async Task RefreshAsync(
        AuthPrincipalKind principalKind,
        CancellationToken cancellationToken
    )
    {
        _logger.LogInformation("Refreshing {PrincipalKind} authentication token", principalKind);

        try
        {
            if (principalKind == AuthPrincipalKind.Admin)
            {
                var result = await _pocketBase.Admin.RefreshAsync(
                    cancellationToken: cancellationToken
                );

                if (result.IsSuccess && !string.IsNullOrWhiteSpace(result.Value?.Token))
                {
                    OnRefreshSucceeded(principalKind);
                    return;
                }

                await OnRefreshFailedAsync(result, principalKind, cancellationToken);
            }
            else
            {
                var result = await _pocketBase.User.RefreshAsync(
                    cancellationToken: cancellationToken
                );

                if (result.IsSuccess && !string.IsNullOrWhiteSpace(result.Value?.Token))
                {
                    OnRefreshSucceeded(principalKind);
                    return;
                }

                await OnRefreshFailedAsync(result, principalKind, cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(
                exception,
                "Authentication refresh for {PrincipalKind} threw an exception",
                principalKind
            );
            ScheduleRefreshRetry(principalKind);
        }
    }

    private void OnRefreshSucceeded(AuthPrincipalKind principalKind)
    {
        lock (_stateLock)
        {
            _consecutiveRefreshFailures = 0;
            _nextRefreshAttemptAt = DateTimeOffset.MinValue;
        }

        _logger.LogInformation(
            "Refreshed {PrincipalKind} authentication token successfully",
            principalKind
        );
    }

    private async Task OnRefreshFailedAsync(
        ResultBase result,
        AuthPrincipalKind principalKind,
        CancellationToken cancellationToken
    )
    {
        var reasons = string.Join(
            Environment.NewLine,
            result.Errors.Select(error => error.Message)
        );

        if (IsAuthenticationFailure(result))
        {
            _logger.LogWarning(
                "Authentication refresh for {PrincipalKind} was rejected: {Reasons}",
                principalKind,
                reasons
            );
            await EndSessionAsync(
                "Your session has expired. Please sign in again.",
                cancellationToken
            );
            return;
        }

        _logger.LogWarning(
            "Authentication refresh for {PrincipalKind} failed: {Reasons}",
            principalKind,
            reasons
        );
        ScheduleRefreshRetry(principalKind);
    }

    private void ScheduleRefreshRetry(AuthPrincipalKind principalKind)
    {
        TimeSpan delay;
        lock (_stateLock)
        {
            _consecutiveRefreshFailures = Math.Min(_consecutiveRefreshFailures + 1, 10);
            var multiplier = 1L << (_consecutiveRefreshFailures - 1);
            var delayTicks = Math.Min(
                _options.InitialRefreshRetryDelay.Ticks * multiplier,
                _options.MaxRefreshRetryDelay.Ticks
            );
            delay = TimeSpan.FromTicks(delayTicks);
            _nextRefreshAttemptAt = _timeProvider.GetUtcNow() + delay;
        }

        _logger.LogInformation(
            "Scheduling next {PrincipalKind} authentication refresh attempt in {Delay}",
            principalKind,
            delay
        );
    }

    private async Task EndSessionAsync(string? toastMessage, CancellationToken cancellationToken)
    {
        lock (_stateLock)
        {
            ResetSessionStateCore();
        }

        var authStore = _pocketBase.AuthStore;
        if (authStore.Token is not null || authStore.Model is not null)
        {
            authStore.Clear();
        }

        if (!string.IsNullOrWhiteSpace(toastMessage))
        {
            await Dispatcher.UIThread.InvokeAsync(() => {
                // TODO: Implement for AtomUI
                // _ = Toast.Show(new ToastOptions(toastMessage));
            });
        }

        await _navigationService.NavigateToLoginAsync(cancellationToken);
    }

    private void ResetSessionStateCore()
    {
        _token = null;
        _principalKind = null;
        _expiresAt = null;
        _authenticated = false;
        _consecutiveRefreshFailures = 0;
        _nextRefreshAttemptAt = DateTimeOffset.MinValue;
    }

    private static AuthPrincipalKind? GetPrincipalKind(IBaseModel? model) =>
        model switch
        {
            AdminModel => AuthPrincipalKind.Admin,
            UserModel => AuthPrincipalKind.User,
            _ => null,
        };

    private static bool IsAuthenticationFailure(ResultBase result)
    {
        foreach (var error in result.Errors)
        {
            if (
                error.Metadata.TryGetValue("Statuscode", out var statusValue)
                && TryGetStatusCode(statusValue, out var statusCode)
                && statusCode is 401 or 403 or 404
            )
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryGetStatusCode(object? value, out int statusCode)
    {
        switch (value)
        {
            case int intValue:
                statusCode = intValue;
                return true;
            case long longValue when longValue is >= int.MinValue and <= int.MaxValue:
                statusCode = (int)longValue;
                return true;
            case string stringValue when int.TryParse(stringValue, out var parsed):
                statusCode = parsed;
                return true;
            default:
                statusCode = 0;
                return false;
        }
    }

    private readonly record struct SessionSnapshot(
        string? Token,
        AuthPrincipalKind? Kind,
        DateTimeOffset? ExpiresAt,
        DateTimeOffset NextRefreshAttemptAt
    )
    {
        public bool WasAuthenticated => Kind is not null && ExpiresAt is not null;
    }
}
