using System.Reflection;
using Alder.Avalonia.Controls;
using AsyncNavigation;
using AsyncNavigation.Abstractions;
using AsyncNavigation.Core;
using Avalonia.Headless.XUnit;
using Docket.Authentication;
using Docket.Navigation;
using Docket.Navigation.Regions;
using Docket.ViewModels;
using Docket.ViewModels.Pages;
using Docket.Views;
using Docket.Views.Pages;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PocketBase.SDK;
using PocketBase.SDK.Abstractions;
using Volo.Abp.DependencyInjection;

namespace Docket.Tests;

public sealed class MainViewModelTests
{
    static MainViewModelTests()
    {
        PageViewRegistry.Register(typeof(HomePageViewModel), typeof(HomePageView).GetViewId());
        PageViewRegistry.Register(
            typeof(SettingsPageViewModel),
            typeof(SettingsPageView).GetViewId()
        );
    }

    [Fact]
    public void Constructor_DoesNotRequireLazyServiceProvider()
    {
        var (viewModel, provider, _) = CreateSubject(injectServices: false);
        using var _ = provider;

        Assert.Empty(viewModel.Pages);
        Assert.Empty(viewModel.FooterPages);
        Assert.Null(viewModel.SelectedPage);
    }

    [AvaloniaFact]
    public async Task OnNavigatedToAsync_PopulatesPagesAndNavigatesToInitialPage()
    {
        var (viewModel, provider, regionProxy) = CreateSubject(injectServices: true);
        using var _ = provider;

        var host = new AlderTransitioningContentControl();
        var region = new AlderTransitioningContentRegion(
            RegionId.Main.Value,
            host,
            provider!,
            useCache: false
        );
        regionProxy.Regions[RegionId.Main.Value] = region;

        await viewModel.OnNavigatedToAsync(
            new NavigationContext
            {
                RegionName = RegionId.MainWindow.Value,
                ViewName = typeof(MainView).GetViewId().Value,
            }
        );

        Assert.Single(viewModel.Pages);
        Assert.IsType<HomePageViewModel>(viewModel.Pages[0]);
        Assert.Single(viewModel.FooterPages);
        Assert.IsType<SettingsPageViewModel>(viewModel.FooterPages[0]);
        Assert.Same(viewModel.Pages[0], viewModel.SelectedPage);
        Assert.Equal("system", viewModel.SelectedThemeKey);
        Assert.Equal([typeof(HomePageView).GetViewId().Value], regionProxy.Navigations);

        region.Dispose();
    }

    [AvaloniaFact]
    public async Task OnNavigatedFromAsync_RemovesAndDisposesMainRegion()
    {
        var (viewModel, provider, regionProxy) = CreateSubject(injectServices: true);
        using var _ = provider;

        var host = new AlderTransitioningContentControl();
        var region = new AlderTransitioningContentRegion(
            RegionId.Main.Value,
            host,
            provider!,
            useCache: false
        );
        regionProxy.Regions[RegionId.Main.Value] = region;

        await viewModel.OnNavigatedFromAsync(
            new NavigationContext
            {
                RegionName = RegionId.MainWindow.Value,
                ViewName = typeof(MainView).GetViewId().Value,
            }
        );

        Assert.False(regionProxy.Regions.ContainsKey(RegionId.Main.Value));
        Assert.Null(host.Tag);
        Assert.Null(host.ContentTemplate);
        Assert.Null(host.Content);
    }

    private static (
        MainViewModel ViewModel,
        ServiceProvider? Provider,
        TrackingRegionManagerProxy RegionProxy
    ) CreateSubject(bool injectServices)
    {
        var manager = DispatchProxy.Create<IRegionManager, TrackingRegionManagerProxy>();
        var proxy = (TrackingRegionManagerProxy)(object)manager;

        var logs = new TestLogCollector();
        var client = new PocketBaseClient(
            new FakePocketBaseTransport(),
            new PocketBaseOptions { BaseUrl = "http://localhost" }
        );
        var authNav = new AuthNavigationService(
            new RegionProvider(manager),
            logs.CreateLogger<AuthNavigationService>()
        );

        ServiceProvider? provider = null;
        ITransientCachedServiceProvider lazyProvider = null!;
        if (injectServices)
        {
            var services = new ServiceCollection();
            services.AddNavigationSupport();
            services.AddSingleton(manager);
            services.AddLogging(builder =>
            {
                builder.ClearProviders();
                builder.AddProvider(logs.CreateProvider());
                builder.SetMinimumLevel(LogLevel.Trace);
            });
            provider = services.BuildServiceProvider();
            lazyProvider = new TransientCachedServiceProvider(provider);
        }

        PageViewModel[] pages =
        [
            new HomePageViewModel(client) { LazyServiceProvider = lazyProvider },
            new SettingsPageViewModel { LazyServiceProvider = lazyProvider },
        ];

        var viewModel = new MainViewModel(pages, client) { LazyServiceProvider = lazyProvider };

        return (viewModel, provider, proxy);
    }

    private class TrackingRegionManagerProxy : DispatchProxy
    {
        public Dictionary<string, IRegion> Regions { get; } = new();
        public List<string> Navigations { get; } = [];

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
                case "RequestNavigateAsync":
                {
                    var viewName = (string)args![1]!;
                    Navigations.Add(viewName);
                    return Task.FromResult(NavigationResult.Success(TimeSpan.Zero));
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
