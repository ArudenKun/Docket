using AsyncAwaitBestPractices;
using AsyncNavigation;
using Docket.Authentication;
using Docket.Navigation.Regions;
using Docket.Views;
using Microsoft.Extensions.Logging;

namespace Docket.Navigation.Interceptors;

public class AuthNavigationInterceptor : NavigationInterceptor
{
    private static readonly ViewId LoginViewId = typeof(LoginView).GetViewId();

    public AuthNavigationInterceptor(
        AuthSessionMonitor authSessionMonitor,
        AuthNavigationService authNavigationService
    )
    {
        AuthSessionMonitor = authSessionMonitor;
        AuthNavigationService = authNavigationService;
    }

    protected AuthSessionMonitor AuthSessionMonitor { get; }

    protected AuthNavigationService AuthNavigationService { get; }

    public override Task OnNavigatingAsync(NavigationContext context)
    {
        if (context.ViewName == LoginViewId.Value)
        {
            Logger.LogDebug("Allowing navigation to the login view");
            return Task.CompletedTask;
        }

        if (AuthSessionMonitor.IsAuthenticated)
        {
            Logger.LogDebug("Allowing navigation because the authentication session is active");
            return Task.CompletedTask;
        }

        if (AuthNavigationService.IsShowingLogin())
        {
            Logger.LogInformation(
                "Canceling protected navigation because authentication is required and the login view is already shown"
            );
            throw new OperationCanceledException(
                "Authentication is required.",
                context.CancellationToken
            );
        }

        Logger.LogInformation(
            "Blocking protected navigation because authentication is required; redirecting to the login view"
        );
        RedirectToLoginAsync()
            .SafeFireAndForget(exception =>
                Logger.LogError(exception, "Failed to redirect to the login view")
            );

        throw new OperationCanceledException(
            "Authentication is required.",
            context.CancellationToken
        );
    }

    private async Task RedirectToLoginAsync()
    {
        // Let the canceled navigation unwind before starting the replacement.
        await Task.Yield();

        if (AuthSessionMonitor.IsAuthenticated || AuthNavigationService.IsShowingLogin())
        {
            Logger.LogDebug("Skipping login redirect because it is no longer needed");
            return;
        }

        await AuthNavigationService.NavigateToLoginAsync();
    }
}
