using AsyncNavigation.Abstractions;
using AsyncNavigation.Core;
using Avalonia.Threading;
using Docket.Navigation.Regions;
using Docket.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Volo.Abp.DependencyInjection;

namespace Docket.Authentication;

public sealed class AuthNavigationService : ISingletonDependency
{
    private static readonly ViewId LoginViewId = typeof(LoginView).GetViewId();

    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<AuthNavigationService> _logger;

    public AuthNavigationService(
        IServiceProvider serviceProvider,
        ILogger<AuthNavigationService> logger
    )
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
    }

    private IRegionManager RegionManager => _serviceProvider.GetRequiredService<IRegionManager>();

    public bool IsShowingLogin() =>
        RegionManager.GetCurrentViewId(RegionId.MainWindow) is { } currentViewId
        && currentViewId.Value == LoginViewId.Value;

    public async Task<NavigationResult?> NavigateToLoginAsync(
        CancellationToken cancellationToken = default
    )
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            var completion = new TaskCompletionSource<NavigationResult?>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );

            // ReSharper disable once AsyncVoidLambda
            Dispatcher.UIThread.Post(async () =>
            {
                try
                {
                    completion.TrySetResult(await NavigateToLoginAsync(cancellationToken));
                }
                catch (OperationCanceledException)
                {
                    completion.TrySetCanceled(cancellationToken);
                }
                catch (Exception exception)
                {
                    completion.TrySetException(exception);
                }
            });

            return await completion.Task;
        }

        if (IsShowingLogin())
        {
            _logger.LogDebug("Skipping navigation to the login view because it is already shown");
            return null;
        }

        _logger.LogInformation("Requesting navigation to the login view");

        try
        {
            var result = await RegionManager.RequestNavigateAsync<LoginView>(
                RegionId.MainWindow,
                cancellationToken: cancellationToken
            );

            if (!result.IsSuccessful)
            {
                _logger.LogWarning(
                    "Navigation to the login view did not succeed: {Status}",
                    result.Status
                );
            }
            else
            {
                _logger.LogInformation(
                    "Navigation to the login view completed with status {Status}",
                    result.Status
                );
            }

            return result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _logger.LogDebug("Navigation to the login view was canceled");
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Failed to navigate to the login view");
            return null;
        }
    }
}
