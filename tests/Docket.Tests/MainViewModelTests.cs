using System.Reflection;
using System.Text.Json;
using Alder.Avalonia.Controls;
using AsyncNavigation;
using AsyncNavigation.Abstractions;
using AsyncNavigation.Core;
using Avalonia;
using Avalonia.Headless.XUnit;
using Docket.Authentication;
using Docket.Navigation;
using Docket.Navigation.Regions;
using Docket.Settings;
using Docket.ViewModels;
using Docket.ViewModels.Pages;
using Docket.Views;
using Docket.Views.Pages;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PocketBase.SDK;
using PocketBase.SDK.Abstractions;
using Volo.Abp.DependencyInjection;

namespace Docket.Tests;

public sealed class MainViewModelTests
{
    static MainViewModelTests()
    {
        PageViewRegistry.Register(typeof(HomePageViewModel), typeof(HomePageView).GetViewId());
    }

    [Fact]
    public void Constructor_DoesNotRequireLazyServiceProvider()
    {
        var (viewModel, provider, _) = CreateSubject(injectServices: false);
        using var _ = provider;

        Assert.Empty(viewModel.Pages);
        Assert.Empty(viewModel.FooterPages);
        Assert.Null(viewModel.SelectedPage);
        Assert.Equal(string.Empty, viewModel.AccountName);
        Assert.Equal(string.Empty, viewModel.AccountEmail);
        Assert.Equal(string.Empty, viewModel.AccountAvatar);
        Assert.Empty(viewModel.AccountActions);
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
        Assert.Empty(viewModel.FooterPages);
        Assert.Same(viewModel.Pages[0], viewModel.SelectedPage);
        Assert.Equal([typeof(HomePageView).GetViewId().Value], regionProxy.Navigations);

        region.Dispose();
    }

    [AvaloniaFact]
    public async Task OnNavigatedToAsync_maps_auth_record_to_account_profile()
    {
        using var document = JsonDocument.Parse(
            """
            {
              "id": "user_1",
              "collectionId": "users_collection_id",
              "collectionName": "users",
              "email": "jane@example.com",
              "name": "Jane",
              "avatar": "avatar.png"
            }
            """
        );
        var authRecord = RecordModel.FromJson(document.RootElement.Clone());

        var (viewModel, provider, regionProxy) = CreateSubject(
            injectServices: true,
            configureClient: client => client.AuthStore.Save("test-token", authRecord)
        );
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

        Assert.Equal("Jane", viewModel.AccountName);
        Assert.Equal("jane@example.com", viewModel.AccountEmail);
        Assert.EndsWith("api/files/users_collection_id/user_1/avatar.png", viewModel.AccountAvatar);
        Assert.Equal(LocaleKeys.SideBarTemplate_SearchPlaceholder, viewModel.SearchPlaceholder);
        Assert.Equal(LocaleKeys.Pages_Home_Name, viewModel.Pages[0].Name);
        Assert.Single(viewModel.AccountActions);
        Assert.Equal(LocaleKeys.Pages_Home_AccountMenu_Settings, viewModel.AccountActions[0].Title);

        region.Dispose();
    }

    [AvaloniaFact]
    public void Theme_changes_from_service_update_the_account_menu()
    {
        var options = new RecordingWritableOptions<AppSettings>(new AppSettings());
        var themeService = new ThemeService(options, NullLogger<ThemeService>.Instance);
        var (viewModel, provider, _) = CreateSubject(
            injectServices: true,
            themeService: themeService
        );

        try
        {
            using var _ = provider;
            using var activation = viewModel.Activator.Activate();
            var changedProperties = new List<string?>();
            viewModel.PropertyChanged += (_, args) => changedProperties.Add(args.PropertyName);

            themeService.SetThemeMode(AlderUserThemeMode.Dark);

            Assert.Equal(AlderUserThemeMode.Dark, viewModel.ThemeMode);
            Assert.Equal(Avalonia.Styling.ThemeVariant.Dark, viewModel.PreviewTheme);
            Assert.Contains(nameof(MainViewModel.ThemeMode), changedProperties);
            Assert.Contains(nameof(MainViewModel.PreviewTheme), changedProperties);
        }
        finally
        {
            Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Default;
        }
    }

    [AvaloniaFact]
    public async Task OnNavigatedFromAsync_leaves_main_region_registered()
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

        Assert.True(regionProxy.Regions.ContainsKey(RegionId.Main.Value));
        Assert.Same(region, regionProxy.Regions[RegionId.Main.Value]);

        region.Dispose();
    }

    private static (
        MainViewModel ViewModel,
        ServiceProvider? Provider,
        TrackingRegionManagerProxy RegionProxy
    ) CreateSubject(
        bool injectServices,
        Action<PocketBaseClient>? configureClient = null,
        ThemeService? themeService = null
    )
    {
        var manager = DispatchProxy.Create<IRegionManager, TrackingRegionManagerProxy>();
        var proxy = (TrackingRegionManagerProxy)(object)manager;

        var logs = new TestLogCollector();
        var client = new PocketBaseClient(
            new FakePocketBaseTransport(),
            new PocketBaseOptions { BaseUrl = "http://localhost" }
        );
        configureClient?.Invoke(client);
        var authService = new AuthService(client, logs.CreateLogger<AuthService>());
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
            new HomePageViewModel(authService) { LazyServiceProvider = lazyProvider },
        ];

        themeService ??= new ThemeService(
            new RecordingWritableOptions<AppSettings>(new AppSettings()),
            NullLogger<ThemeService>.Instance
        );
        var viewModel = new MainViewModel(pages, authService, themeService)
        {
            LazyServiceProvider = lazyProvider,
        };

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
