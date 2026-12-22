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
            return Task.CompletedTask;

        if (AuthSessionMonitor.IsAuthenticated)
            return Task.CompletedTask;

        if (AuthNavigationService.IsShowingLogin())
            throw new OperationCanceledException(
                "Authentication is required.",
                context.CancellationToken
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
            return;

        await AuthNavigationService.NavigateToLoginAsync();
    }
}
