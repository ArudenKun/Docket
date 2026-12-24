using Alder.Avalonia.Controls;
using AsyncAwaitBestPractices;
using Avalonia.Threading;
using Docket.Core.PocketBase;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PocketBase.SDK.Abstractions;
using Volo.Abp.DependencyInjection;

namespace Docket.Authentication;

[ExposeServices(typeof(IHostedService), IncludeSelf = true)]
public sealed class AuthSessionMonitor : IHostedService, IDisposable, ISingletonDependency
{
    private const string ExpiredSessionMessage = "Your session has expired. Please sign in again.";
    private const string IdleSessionMessage = "You were signed out due to inactivity.";

    private static readonly AsyncLocal<RefreshOrigin?> ActiveRefreshOrigin = new();

    private readonly IPocketBaseClient _pocketBaseClient;
    private readonly UserActivityMonitor _activityMonitor;
    private readonly AuthNavigationService _navigationService;
    private readonly AuthSessionOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<AuthSessionMonitor> _logger;
    private readonly SemaphoreSlim _sessionGate = new(1, 1);
    private readonly Lock _stateLock = new();
    private readonly CancellationTokenSource _shutdownCts = new();

    private Task? _loopTask;
    private IDisposable? _authStoreSubscription;
    private int _started;
    private int _disposed;

    private CancellationTokenSource? _refreshCancellation;
    private RefreshOrigin? _refreshOrigin;
    private bool _refreshInProgress;
    private bool _refreshInvalidated;
    private bool _refreshClearedStore;
    private string? _refreshAcceptedToken;
    private RecordModel? _refreshAcceptedRecord;

    private string? _token;
    private AuthPrincipalKind? _principalKind;
    private DateTimeOffset? _expiresAt;
    private bool _authenticated;
    private int _consecutiveRefreshFailures;
    private DateTimeOffset _nextRefreshAttemptAt = DateTimeOffset.MinValue;
    private long _stateVersion;

    public AuthSessionMonitor(
        IPocketBaseClient pocketBaseClient,
        UserActivityMonitor activityMonitor,
        AuthNavigationService navigationService,
        IOptions<AuthSessionOptions> options,
        TimeProvider timeProvider,
        ILogger<AuthSessionMonitor> logger
    )
    {
        _pocketBaseClient = pocketBaseClient;
        _activityMonitor = activityMonitor;
        _navigationService = navigationService;
        _options = options.Value;
        _timeProvider = timeProvider;
        _logger = logger;

        // Seed state before the UI starts navigating so existing sessions are recognized
        // even if the Avalonia window loads before StartAsync runs.
        UpdateState(
            _pocketBaseClient.AuthStore.Token,
            _pocketBaseClient.AuthStore.Record,
            fromRefresh: false
        );
    }

    public bool IsAuthenticated
    {
        get
        {
            lock (_stateLock)
            {
                return IsAuthenticatedCoreLocked();
            }
        }
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _started, 1) != 0)
            return Task.CompletedTask;

        _logger.LogInformation("Starting authentication session monitor");

        _authStoreSubscription = _pocketBaseClient.AuthStore.OnChange(OnAuthStoreChanged);
        UpdateState(
            _pocketBaseClient.AuthStore.Token,
            _pocketBaseClient.AuthStore.Record,
            fromRefresh: false
        );

        string? token;
        long version;
        lock (_stateLock)
        {
            token = _token;
            version = _stateVersion;
        }

        ClearUnusableAuthStateIfNeeded(token, version);

        _loopTask = RunLoopAsync(_shutdownCts.Token);
        _logger.LogInformation(
            "Authentication session monitor started (authenticated: {IsAuthenticated})",
            IsAuthenticated
        );
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _started, 0) == 0)
            return;

        _logger.LogInformation("Stopping authentication session monitor");

        Interlocked.Exchange(ref _authStoreSubscription, null)?.Dispose();

        try
        {
            await _shutdownCts.CancelAsync();
        }
        catch (ObjectDisposedException)
        {
            return;
        }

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
            return;
        }

        _logger.LogInformation("Authentication session monitor stopped");
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        Interlocked.Exchange(ref _authStoreSubscription, null)?.Dispose();
        _shutdownCts.Cancel();
        _shutdownCts.Dispose();
        _sessionGate.Dispose();
    }

    private void OnAuthStoreChanged(string token, RecordModel? model)
    {
        if (Volatile.Read(ref _disposed) != 0)
            return;

        // AuthStore.Clear() is also invoked by the SDK transport (e.g. AutoClearAuthStore
        // on 401 responses) while a refresh call is in flight. Only a Save result from the
        // refresh operation itself should be treated as originating from the refresh.
        var isClearedState = token.Length == 0 && model is null;
        var fromRefresh =
            !isClearedState && ReferenceEquals(ActiveRefreshOrigin.Value, _refreshOrigin);
        _logger.LogDebug(
            "Authentication store change observed (cleared: {IsCleared}, fromRefresh: {FromRefresh})",
            isClearedState,
            fromRefresh
        );
        UpdateState(token, model, fromRefresh);
    }

    private void UpdateState(string? token, RecordModel? model, bool fromRefresh)
    {
        bool wasAuthenticated;
        bool isAuthenticated;
        bool authStateChanged = false;
        bool principalChanged = false;
        AuthPrincipalKind? previousPrincipalKind;
        AuthPrincipalKind? currentPrincipalKind = null;
        bool redirectAfterLogout = false;
        bool restoreAcceptedSession = false;
        bool clearRejectedRefresh = false;
        string? acceptedToken = null;
        RecordModel? acceptedRecord = null;
        CancellationTokenSource? refreshCancellation = null;

        lock (_stateLock)
        {
            wasAuthenticated = _authenticated;
            previousPrincipalKind = _principalKind;
            var now = _timeProvider.GetUtcNow();

            if (_refreshInProgress && fromRefresh && _refreshInvalidated)
            {
                // A late Save from a canceled/superseded refresh must not replace a newer
                // external session (or revive a session the user has already been signed out of).
                restoreAcceptedSession = _refreshAcceptedToken is not null;
                acceptedToken = _refreshAcceptedToken;
                acceptedRecord = _refreshAcceptedRecord;
                clearRejectedRefresh = !restoreAcceptedSession;
                isAuthenticated = _authenticated;
            }
            else
            {
                _token = token;
                _principalKind = GetPrincipalKind(model);
                _expiresAt = null;

                if (
                    _principalKind is not null
                    && AuthTokenHelper.TryGetExpiry(token, out var parsedExpiry)
                    && parsedExpiry > now
                )
                {
                    _expiresAt = parsedExpiry;
                }

                _authenticated = _expiresAt is not null;
                isAuthenticated = _authenticated;
                currentPrincipalKind = _principalKind;
                authStateChanged = wasAuthenticated != isAuthenticated;
                principalChanged =
                    wasAuthenticated
                    && isAuthenticated
                    && previousPrincipalKind != currentPrincipalKind;
                _stateVersion++;

                if (isAuthenticated)
                {
                    _consecutiveRefreshFailures = 0;
                    _nextRefreshAttemptAt = DateTimeOffset.MinValue;
                }

                if (_refreshInProgress && !fromRefresh)
                {
                    // Any external store mutation while a refresh is in flight makes the
                    // refresh response stale. Remember the replacement session (if any) so
                    // a late Save can be rolled back or rejected.
                    _refreshInvalidated = true;

                    if (wasAuthenticated && !isAuthenticated)
                        _refreshClearedStore = true;

                    if (isAuthenticated)
                    {
                        _refreshAcceptedToken = token;
                        _refreshAcceptedRecord = model;
                    }
                    else
                    {
                        _refreshAcceptedToken = null;
                        _refreshAcceptedRecord = null;
                    }

                    refreshCancellation = _refreshCancellation;
                }
                else if (!_refreshInProgress && wasAuthenticated && !isAuthenticated)
                {
                    redirectAfterLogout = true;
                }
            }
        }

        if (authStateChanged)
        {
            if (isAuthenticated)
            {
                _logger.LogInformation(
                    "Authentication session established for {PrincipalKind}",
                    currentPrincipalKind
                );
            }
            else
            {
                _logger.LogInformation(
                    "Authentication session ended (previous principal: {PreviousPrincipalKind})",
                    previousPrincipalKind
                );
            }
        }
        else if (principalChanged)
        {
            _logger.LogInformation(
                "Authentication session principal changed from {PreviousPrincipalKind} to {PrincipalKind}",
                previousPrincipalKind,
                currentPrincipalKind
            );
        }

        if (refreshCancellation is not null)
        {
            try
            {
                refreshCancellation.Cancel();
            }
            catch (ObjectDisposedException) { }
        }

        if (restoreAcceptedSession)
        {
            _logger.LogDebug(
                "Ignoring late refresh result because a newer authentication session is active"
            );
            var previousOrigin = ActiveRefreshOrigin.Value;
            ActiveRefreshOrigin.Value = null;
            try
            {
                var authStore = _pocketBaseClient.AuthStore;
                if (string.Equals(authStore.Token, token ?? string.Empty, StringComparison.Ordinal))
                {
                    authStore.Save(acceptedToken, acceptedRecord);
                }
            }
            finally
            {
                ActiveRefreshOrigin.Value = previousOrigin;
            }

            return;
        }

        if (clearRejectedRefresh)
        {
            _logger.LogDebug(
                "Ignoring late refresh result and clearing the authentication session"
            );
            var previousOrigin = ActiveRefreshOrigin.Value;
            ActiveRefreshOrigin.Value = null;
            try
            {
                ClearAuthStore();
            }
            finally
            {
                ActiveRefreshOrigin.Value = previousOrigin;
            }

            return;
        }

        if (!wasAuthenticated && isAuthenticated)
        {
            _activityMonitor.Touch();
        }
        else if (redirectAfterLogout)
        {
            QueueExternalLogoutRedirect();
        }
    }

    private void QueueExternalLogoutRedirect()
    {
        if (Volatile.Read(ref _disposed) != 0)
            return;

        _logger.LogInformation("Redirecting to the login view after an external logout");
        RedirectAfterExternalLogoutAsync()
            .SafeFireAndForget(exception =>
                _logger.LogError(exception, "Failed to redirect to the login view after logout")
            );
    }

    private async Task RedirectAfterExternalLogoutAsync()
    {
        try
        {
            await _sessionGate.WaitAsync(_shutdownCts.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        try
        {
            if (Volatile.Read(ref _disposed) != 0)
                return;

            lock (_stateLock)
            {
                if (IsAuthenticatedCoreLocked())
                    return;
            }

            try
            {
                await _navigationService.NavigateToLoginAsync(_shutdownCts.Token);
            }
            catch (OperationCanceledException) when (_shutdownCts.IsCancellationRequested) { }
        }
        finally
        {
            try
            {
                _sessionGate.Release();
            }
            catch (ObjectDisposedException) { }
            catch (SemaphoreFullException) { }
        }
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
                    _nextRefreshAttemptAt,
                    _stateVersion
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
                        ExpiredSessionMessage,
                        cancellationToken,
                        snapshot.Version
                    );
                }
                else
                {
                    // Remove stale/expired/malformed auth state even when the SDK considers
                    // it invalid and therefore would not clear it itself.
                    ClearUnusableAuthStateIfNeeded(snapshot.Token, snapshot.Version);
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
                await EndSessionAsync(IdleSessionMessage, cancellationToken, snapshot.Version);
                return;
            }

            var expiresAt = snapshot.ExpiresAt!.Value;
            var hasRecentActivity =
                now - _activityMonitor.LastActivityAt <= _options.ActivityWindow;
            var refreshDue = expiresAt - now <= _options.RefreshWindow;
            var refreshAllowed = now >= snapshot.NextRefreshAttemptAt;

            if (refreshDue && !hasRecentActivity && snapshot.Kind is { } inactiveKind)
            {
                _logger.LogDebug(
                    "Skipping {PrincipalKind} authentication refresh because there has been no recent user activity",
                    inactiveKind
                );
            }
            else if (refreshDue && !refreshAllowed && snapshot.Kind is { } retryKind)
            {
                _logger.LogDebug(
                    "Skipping {PrincipalKind} authentication refresh until the retry window opens",
                    retryKind
                );
            }
            else if (
                refreshDue
                && hasRecentActivity
                && refreshAllowed
                && snapshot.Kind is { } principalKind
                && snapshot.Token is { Length: > 0 } token
            )
            {
                await RefreshAsync(principalKind, token, snapshot.Version, cancellationToken);
            }
        }
        finally
        {
            _sessionGate.Release();
        }
    }

    private async Task RefreshAsync(
        AuthPrincipalKind principalKind,
        string expectedToken,
        long expectedStateVersion,
        CancellationToken cancellationToken
    )
    {
        if (
            !string.Equals(
                _pocketBaseClient.AuthStore.Token,
                expectedToken,
                StringComparison.Ordinal
            )
        )
        {
            _logger.LogDebug(
                "Skipping {PrincipalKind} token refresh because the auth store changed",
                principalKind
            );
            return;
        }

        lock (_stateLock)
        {
            if (
                _refreshInProgress
                || _stateVersion != expectedStateVersion
                || !IsAuthenticatedCoreLocked()
                || _principalKind != principalKind
            )
            {
                _logger.LogDebug(
                    "Skipping {PrincipalKind} token refresh because the session changed",
                    principalKind
                );
                return;
            }
        }

        _logger.LogInformation("Refreshing {PrincipalKind} authentication token", principalKind);

        using var refreshCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var origin = new RefreshOrigin();
        lock (_stateLock)
        {
            _refreshCancellation = refreshCts;
            _refreshOrigin = origin;
            _refreshInProgress = true;
            _refreshInvalidated = false;
            _refreshClearedStore = false;
            _refreshAcceptedToken = null;
            _refreshAcceptedRecord = null;
        }

        try
        {
            RecordAuthResponse<RecordModel> response;
            var previousOrigin = ActiveRefreshOrigin.Value;
            ActiveRefreshOrigin.Value = origin;
            try
            {
                if (principalKind == AuthPrincipalKind.SuperUser)
                {
                    response = await _pocketBaseClient.SuperUsers.AuthRefreshAsync(
                        cancellationToken: refreshCts.Token
                    );
                }
                else
                {
                    response = await _pocketBaseClient.Users.AuthRefreshAsync(
                        cancellationToken: refreshCts.Token
                    );
                }
            }
            finally
            {
                ActiveRefreshOrigin.Value = previousOrigin;
            }

            bool invalidated;
            bool authenticated;
            bool principalMatches;
            bool tokenMatchesStore;
            lock (_stateLock)
            {
                invalidated = _refreshInvalidated;
                authenticated = IsAuthenticatedCoreLocked();
                principalMatches = _principalKind == principalKind;
                tokenMatchesStore =
                    !string.IsNullOrWhiteSpace(response.Token)
                    && string.Equals(
                        _pocketBaseClient.AuthStore.Token,
                        response.Token,
                        StringComparison.Ordinal
                    );
            }

            if (invalidated)
            {
                if (authenticated)
                {
                    _logger.LogInformation(
                        "Refreshing {PrincipalKind} authentication token was superseded by a newer session",
                        principalKind
                    );
                }
                else
                {
                    _logger.LogInformation(
                        "Authentication refresh for {PrincipalKind} stopped after the session was cleared",
                        principalKind
                    );
                }

                return;
            }

            if (!authenticated || !principalMatches || !tokenMatchesStore)
            {
                _logger.LogWarning(
                    "Authentication refresh for {PrincipalKind} did not produce a usable session",
                    principalKind
                );
                await EndSessionAsync(ExpiredSessionMessage, cancellationToken);
                return;
            }

            OnRefreshSucceeded(principalKind);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            bool invalidated;
            bool authenticated;
            lock (_stateLock)
            {
                invalidated = _refreshInvalidated;
                authenticated = IsAuthenticatedCoreLocked();
            }

            if (invalidated)
            {
                _logger.LogInformation(
                    "Authentication refresh for {PrincipalKind} was canceled because the auth state changed (authenticated: {Authenticated})",
                    principalKind,
                    authenticated
                );
            }
            else
            {
                _logger.LogWarning(
                    "Authentication refresh for {PrincipalKind} was canceled",
                    principalKind
                );
                ScheduleRefreshRetry(principalKind);
            }
        }
        catch (PocketBaseException exception)
        {
            bool invalidated;
            bool authenticated;
            lock (_stateLock)
            {
                invalidated = _refreshInvalidated;
                authenticated = IsAuthenticatedCoreLocked();
            }

            if (invalidated && authenticated)
            {
                _logger.LogInformation(
                    "Ignoring {PrincipalKind} refresh failure (status {Status}) because a newer session is active",
                    principalKind,
                    exception.Status
                );
            }
            else if (invalidated && !IsAuthenticationFailure(exception.Status))
            {
                _logger.LogInformation(
                    "Authentication refresh for {PrincipalKind} stopped after the session was cleared (status {Status})",
                    principalKind,
                    exception.Status
                );
            }
            else
            {
                await OnRefreshFailedAsync(exception, principalKind, cancellationToken);
            }
        }
        catch (Exception exception)
        {
            bool invalidated;
            bool authenticated;
            lock (_stateLock)
            {
                invalidated = _refreshInvalidated;
                authenticated = IsAuthenticatedCoreLocked();
            }

            if (invalidated && authenticated)
            {
                _logger.LogWarning(
                    exception,
                    "Ignoring {PrincipalKind} refresh error because a newer session is active",
                    principalKind
                );
            }
            else if (invalidated)
            {
                _logger.LogInformation(
                    exception,
                    "Authentication refresh for {PrincipalKind} stopped after the session was cleared",
                    principalKind
                );
            }
            else
            {
                _logger.LogWarning(
                    exception,
                    "Authentication refresh for {PrincipalKind} threw an exception",
                    principalKind
                );
                ScheduleRefreshRetry(principalKind);
            }
        }
        finally
        {
            bool redirectAfterLogout = false;
            lock (_stateLock)
            {
                _refreshCancellation = null;
                _refreshOrigin = null;
                _refreshInProgress = false;

                if (_refreshClearedStore && !IsAuthenticatedCoreLocked())
                    redirectAfterLogout = true;

                _refreshInvalidated = false;
                _refreshClearedStore = false;
                _refreshAcceptedToken = null;
                _refreshAcceptedRecord = null;
            }

            if (redirectAfterLogout && !cancellationToken.IsCancellationRequested)
                QueueExternalLogoutRedirect();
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
        PocketBaseException exception,
        AuthPrincipalKind principalKind,
        CancellationToken cancellationToken
    )
    {
        var status = exception.Status;
        var message = exception.Message;

        if (IsAuthenticationFailure(status))
        {
            _logger.LogWarning(
                "Authentication refresh for {PrincipalKind} was rejected (status {Status}): {Reasons}",
                principalKind,
                status,
                message
            );
            await EndSessionAsync(ExpiredSessionMessage, cancellationToken);
            return;
        }

        _logger.LogWarning(
            "Authentication refresh for {PrincipalKind} failed (status {Status}): {Reasons}",
            principalKind,
            status,
            message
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

    private async Task EndSessionAsync(
        string? toastMessage,
        CancellationToken cancellationToken,
        long? expectedStateVersion = null
    )
    {
        string? tokenToEnd;
        lock (_stateLock)
        {
            if (expectedStateVersion is { } expectedVersion && _stateVersion != expectedVersion)
            {
                return;
            }

            tokenToEnd = _token;
            ResetSessionStateCore();

            if (_refreshInProgress)
            {
                // This logout is already handled here; do not schedule a second external
                // logout redirect when the refresh unwinds and allow no stale accepted session.
                _refreshClearedStore = false;
                _refreshAcceptedToken = null;
                _refreshAcceptedRecord = null;
            }
        }

        var authStore = _pocketBaseClient.AuthStore;
        if (!string.Equals(authStore.Token, tokenToEnd ?? string.Empty, StringComparison.Ordinal))
        {
            // The store was replaced by a newer login while this session was ending.
            _logger.LogDebug(
                "Skipping session end because the authentication store was replaced by a newer login"
            );
            return;
        }

        _logger.LogInformation(
            "Ending authentication session: {Reason}",
            string.IsNullOrWhiteSpace(toastMessage) ? "Session ended" : toastMessage
        );
        ClearAuthStore();

        if (IsAuthenticated || Volatile.Read(ref _disposed) != 0)
            return;

        if (!string.IsNullOrWhiteSpace(toastMessage))
        {
            try
            {
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    _ = Toast.Show(new ToastOptions(toastMessage));
                });
            }
            catch (Exception exception)
            {
                _logger.LogWarning(exception, "Failed to display the session notification");
            }
        }

        if (IsAuthenticated || Volatile.Read(ref _disposed) != 0)
            return;

        _logger.LogInformation("Navigating to the login view after ending the session");
        await _navigationService.NavigateToLoginAsync(cancellationToken);
    }

    private void ClearUnusableAuthStateIfNeeded(string? expectedToken, long expectedStateVersion)
    {
        var authStore = _pocketBaseClient.AuthStore;
        if (authStore.Token.Length == 0 && authStore.Record is null)
            return;

        lock (_stateLock)
        {
            if (
                _stateVersion != expectedStateVersion
                || IsAuthenticatedCoreLocked()
                || !string.Equals(
                    authStore.Token,
                    expectedToken ?? string.Empty,
                    StringComparison.Ordinal
                )
            )
            {
                return;
            }
        }

        _logger.LogInformation("Clearing unusable authentication state");
        ClearAuthStore();
    }

    private void ClearAuthStore()
    {
        var authStore = _pocketBaseClient.AuthStore;
        if (authStore.Token.Length == 0 && authStore.Record is null)
            return;

        authStore.Clear();
    }

    private void ResetSessionStateCore()
    {
        _token = null;
        _principalKind = null;
        _expiresAt = null;
        _authenticated = false;
        _consecutiveRefreshFailures = 0;
        _nextRefreshAttemptAt = DateTimeOffset.MinValue;
        _stateVersion++;
    }

    private bool IsAuthenticatedCoreLocked() =>
        _authenticated
        && _principalKind is not null
        && _expiresAt is { } expiresAt
        && expiresAt > _timeProvider.GetUtcNow();

    private static AuthPrincipalKind? GetPrincipalKind(RecordModel? model) =>
        model?.CollectionName switch
        {
            PocketBaseCollections.System.SuperUsers => AuthPrincipalKind.SuperUser,
            PocketBaseCollections.Users => AuthPrincipalKind.User,
            _ => null,
        };

    private static bool IsAuthenticationFailure(int status) => status is 401 or 403 or 404;

    private sealed class RefreshOrigin;

    private readonly record struct SessionSnapshot(
        string? Token,
        AuthPrincipalKind? Kind,
        DateTimeOffset? ExpiresAt,
        DateTimeOffset NextRefreshAttemptAt,
        long Version
    )
    {
        public bool WasAuthenticated => Kind is not null && ExpiresAt is not null;
    }
}
