using AsyncNavigation.Abstractions;
using AsyncNavigation.Core;
using Avalonia.Controls;
using Configuration.Writable;
using Docket.Authentication;
using Docket.Core;
using Docket.Navigation.Indicators;
using Docket.Navigation.Regions;
using Docket.Networking;
using Docket.Settings;
using Docket.ViewModels;
using Docket.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PocketBaseSharp;
using ReactiveUI;
using ServiceScan.SourceGenerator;
using Volo.Abp.Autofac;
using Volo.Abp.Modularity;
using Volo.Abp.VirtualFileSystem;

namespace Docket;

[DependsOn(typeof(AbpAutofacModule), typeof(DocketCoreModule))]
public partial class DocketModule : AbpModule
{
    public override void PreConfigureServices(ServiceConfigurationContext context)
    {
        context.Services.AddConventionalRegistrar(new ViewConventionalRegistrar());
        context.Services.AddConventionalRegistrar(new ViewModelConventionalRegistrar());

        //var appPaths = context.Services.GetSingletonInstance<AppPaths>();
        context.Services.AddWritableOptions<ApiSettings>(options =>
        {
            options.SectionName = "Api";
            options.UseDataAnnotationsValidation = true;
            options.UseExecutableDirectory().AddFilePath("appsettings.json");
        });
    }

    public override void ConfigureServices(ServiceConfigurationContext context)
    {
        Configure<AbpVirtualFileSystemOptions>(options =>
        {
            options.FileSets.AddEmbedded<DocketModule>();
        });

        context.Services.AddSingleton(sp =>
        {
            var handler = new PocketBaseHttpHandler(
                sp.GetRequiredService<ILogger<PocketBaseHttpHandler>>()
            )
            {
                InnerHandler = new HttpClientHandler(),
            };

            var httpClient = new HttpClient(handler);

            return new PocketBase(
                sp.GetRequiredService<IOptions<ApiSettings>>().Value.Url,
                httpClient: httpClient
            );
        });

        context.Services.AddSingleton(TimeProvider.System);
        context.Services.AddSingleton<UserActivityMonitor>();
        context.Services.AddSingleton<AuthNavigationService>();
        context.Services.AddSingleton<AuthSessionMonitor>();
        context.Services.AddSingleton<IHostedService>(sp =>
            sp.GetRequiredService<AuthSessionMonitor>()
        );

        context.Services.AddSingleton(MessageBus.Current);

        ConfigureNavigation(context);
    }

    private static void ConfigureNavigation(ServiceConfigurationContext context)
    {
        context
            .Services.AddNavigationSupport()
            .RegisterInnerIndicatorProvider<AlderInnerIndicatorProvider>()
            .RegisterRegionAdapter<AlderTransitioningContentRegionAdapter>();
        RegisterViews(context.Services);
        RegisterNavigationInterceptors(context.Services);
    }

    [ScanForTypes(
        AssignableTo = typeof(IViewFor<>),
        ExcludeAssignableTo = typeof(Window),
        Handler = nameof(RegisterViewHandler)
    )]
    private static partial void RegisterViews(IServiceCollection services);

    private static readonly Dictionary<
        Type,
        Func<IServiceProvider, Type, object>
    > AwareInterfaceMappings = new()
    {
        { typeof(INavigationAware), (sp, vmType) => sp.GetRequiredService(vmType) },
        { typeof(IDialogAware), (sp, vmType) => sp.GetRequiredService(vmType) },
    };

    private static void RegisterViewHandler<TView, TViewModel>(IServiceCollection services)
        where TView : IViewFor<TViewModel>
        where TViewModel : ViewModel
    {
        var viewType = typeof(TView);
        var viewModelType = typeof(TViewModel);
        var viewId = viewType.GetViewId().Value;

        services.AddKeyedTransient<IView>(viewId, (sp, _) =>
        {
            var view = (IView)sp.GetRequiredService(viewType);
            view.DataContext = sp.GetRequiredService(viewModelType);
            return view;
        });

        RegisterAwareInterfaces(viewId);

        var tracker = services.GetSingletonInstance<IRegistrationTracker>();
        tracker.Register(RegistryCategory.View, viewId);
        tracker.Register(RegistryCategory.Navigation, viewId);
        tracker.Register(RegistryCategory.Dialog, viewId);
        return;

        void RegisterAwareInterfaces(string name)
        {
            var hasMapping = false;

            foreach (var (awareInterface, factory) in AwareInterfaceMappings)
            {
                if (!awareInterface.IsAssignableFrom(viewModelType))
                    continue;

                hasMapping = true;
                services.AddKeyedTransient(awareInterface, name, (sp, _) =>
                    factory(sp, viewModelType)
                );
            }

            if (!hasMapping)
            {
                throw new InvalidOperationException(
                    $"ViewModel type '{viewModelType.Name}' (for View '{viewType.Name}') must implement at least one of the following interfaces: {string.Join(", ", AwareInterfaceMappings.Keys.Select(t => t.Name))}"
                );
            }
        }
    }

    [GenerateServiceRegistrations(
        AssignableTo = typeof(INavigationInterceptor),
        Lifetime = ServiceLifetime.Singleton
    )]
    private static partial void RegisterNavigationInterceptors(IServiceCollection services);
}
