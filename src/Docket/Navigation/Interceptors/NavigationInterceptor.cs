using AsyncNavigation;
using AsyncNavigation.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Volo.Abp.DependencyInjection;

namespace Docket.Navigation.Interceptors;

public abstract class NavigationInterceptor : INavigationInterceptor
{
    public required ITransientCachedServiceProvider LazyServiceProvider { protected get; init; }

    protected IServiceProvider ServiceProvider =>
        LazyServiceProvider.GetRequiredService<IServiceProvider>();

    protected ILoggerFactory LoggerFactory =>
        LazyServiceProvider.GetRequiredService<ILoggerFactory>();

    protected ILogger Logger =>
        LazyServiceProvider.GetService<ILogger>(_ =>
            LoggerFactory.CreateLogger(GetType().FullName!)
        );

    protected IRegionManager RegionManager =>
        LazyServiceProvider.GetRequiredService<IRegionManager>();

    public virtual Task OnNavigatingAsync(NavigationContext context)
    {
        return Task.CompletedTask;
    }

    public virtual Task OnNavigatedAsync(NavigationContext context)
    {
        return Task.CompletedTask;
    }
}
