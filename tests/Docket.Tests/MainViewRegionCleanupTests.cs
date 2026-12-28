using System.Reflection;
using Alder.Avalonia.Controls;
using AsyncNavigation;
using AsyncNavigation.Abstractions;
using AsyncNavigation.Core;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Headless.XUnit;
using Docket.Navigation.Interceptors;
using Docket.Navigation.Regions;
using Docket.Views;
using Docket.Views.Pages;
using Microsoft.Extensions.DependencyInjection;

namespace Docket.Tests;

public sealed class MainViewRegionCleanupTests
{
    [AvaloniaFact]
    public async Task OnNavigatedAsync_RemovesMainRegionWhenLeavingForLoginView()
    {
        var manager = DispatchProxy.Create<IRegionManager, TrackingRegionManagerProxy>();
        var proxy = (TrackingRegionManagerProxy)(object)manager;
        using var provider = CreateProvider(manager);
        var host = CreateHost();
        var region = new AlderTransitioningContentRegion(
            RegionId.Main.Value,
            host,
            provider,
            useCache: false
        );
        proxy.Regions[RegionId.Main.Value] = region;
        var interceptor = new MainViewRegionCleanupInterceptor(manager);

        await interceptor.OnNavigatedAsync(
            new NavigationContext
            {
                RegionName = RegionId.MainWindow.Value,
                ViewName = typeof(LoginView).GetViewId().Value,
            }
        );

        Assert.False(proxy.Regions.ContainsKey(RegionId.Main.Value));
        Assert.Null(host.Tag);
        Assert.Null(host.ContentTemplate);
        Assert.Null(host.Content);

        // The old view may still be retained by navigation history, so a later view must be
        // able to register the same region name again.
        var replacement = new AlderTransitioningContentRegion(
            RegionId.Main.Value,
            CreateHost(),
            provider,
            useCache: false
        );
        proxy.Regions.Add(RegionId.Main.Value, replacement);
        replacement.Dispose();
    }

    [AvaloniaFact]
    public async Task OnNavigatedAsync_LeavesMainRegionForMainViewOrNestedNavigation()
    {
        var manager = DispatchProxy.Create<IRegionManager, TrackingRegionManagerProxy>();
        var proxy = (TrackingRegionManagerProxy)(object)manager;
        using var provider = CreateProvider(manager);
        var host = CreateHost();
        var region = new AlderTransitioningContentRegion(
            RegionId.Main.Value,
            host,
            provider,
            useCache: false
        );
        proxy.Regions[RegionId.Main.Value] = region;
        var interceptor = new MainViewRegionCleanupInterceptor(manager);

        await interceptor.OnNavigatedAsync(
            new NavigationContext
            {
                RegionName = RegionId.MainWindow.Value,
                ViewName = typeof(MainView).GetViewId().Value,
            }
        );
        await interceptor.OnNavigatedAsync(
            new NavigationContext
            {
                RegionName = RegionId.Main.Value,
                ViewName = typeof(HomePageView).GetViewId().Value,
            }
        );

        Assert.Same(region, proxy.Regions[RegionId.Main.Value]);
        Assert.NotNull(host.Tag);
        Assert.NotNull(host.ContentTemplate);

        region.Dispose();
    }

    private static ServiceProvider CreateProvider(IRegionManager manager)
    {
        var services = new ServiceCollection();
        services.AddNavigationSupport();
        services.AddSingleton(manager);
        return services.BuildServiceProvider();
    }

    private static AlderTransitioningContentControl CreateHost() =>
        new()
        {
            Tag = new object(),
            ContentTemplate = new FuncDataTemplate<object>((_, _) => new Border()),
        };

    private class TrackingRegionManagerProxy : DispatchProxy
    {
        public Dictionary<string, IRegion> Regions { get; } = [];

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod is null)
                return null;

            switch (targetMethod.Name)
            {
                case "TryGetRegion":
                {
                    var key = (string)args![0]!;
                    if (Regions.TryGetValue(key, out var region))
                    {
                        args[1] = region;
                        return true;
                    }

                    args[1] = null;
                    return false;
                }
                case "TryRemoveRegion":
                {
                    var key = (string)args![0]!;
                    if (Regions.Remove(key, out var region))
                    {
                        args[1] = region;
                        return true;
                    }

                    args[1] = null;
                    return false;
                }
                case "get_Regions":
                    return Regions;
                default:
                    return targetMethod.ReturnType.IsValueType
                        ? Activator.CreateInstance(targetMethod.ReturnType)
                        : null;
            }
        }
    }
}
