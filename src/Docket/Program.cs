using Autofac;
using Autofac.Extensions.DependencyInjection;
using Avalonia;
using Avalonia.Controls;
using Docket.Core;
using Docket.Core.IO;
using Docket.Views;
using HotAvalonia;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ReactiveUI.Avalonia;
using ReactiveUI.Builder;
using ReactiveUI.Hosting.Extensions.Avalonia;
using Serilog;
using Splat;
using Splat.Autofac;
using Volo.Abp.Autofac;
using Volo.Abp.Threading;

namespace Docket;

public static class Program
{
    private const bool IsDebug
#if DEBUG
    = true;
#else
    = false;
#endif

    // Initialization code. Don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
    // yet and stuff might break.
    [STAThread]
    public static void Main(string[] args)
    {
        var isPortable = File.Exists(".portable") || IsDebug;
        var appPaths = isPortable
            ? AppPaths.Portable(AppContext.BaseDirectory)
            : AppPaths.For(DocketConsts.Name);
        Environment.SetEnvironmentVariable(
            "LOG_BASE_PATH",
            appPaths.Logs,
            EnvironmentVariableTarget.Process
        );

        Log.Logger = new LoggerConfiguration()
            .WriteTo.Async(c => c.File(Path.Combine(appPaths.Logs, "logs.txt")))
            .WriteTo.Async(c => c.Console())
            .CreateBootstrapLogger();

        try
        {
            var builder = CreateHostBuilder(args, appPaths, out var autofacResolver);
            var host = builder.Build();
            AsyncHelper.RunSync(host.InitializeAsync);
            var autofacRoot = host.Services.GetAutofacRoot();
            autofacResolver.SetLifetimeScope(autofacRoot);
            host.Run();
        }
        catch (Exception ex)
        {
            Log.ForContext(Serilog.Core.Constants.SourceContextPropertyName, DocketConsts.Name)
                .Fatal(ex, "Host terminated unexpectedly");
            throw;
        }
        finally
        {
            Log.CloseAndFlush();
        }
    }

    public static HostApplicationBuilder CreateHostBuilder(
        string[] args,
        AppPaths appPaths,
        out AutofacDependencyResolver autofacResolver
    )
    {
        var builder = Host.CreateApplicationBuilder(args);

        var containerBuilder = new ContainerBuilder();
        autofacResolver = containerBuilder.UseAutofacDependencyResolver();
        containerBuilder.RegisterInstance(autofacResolver);

        _ = AppLocator
            .CurrentMutable.CreateReactiveUIBuilder()
            .WithRegistration(static r => r.InitializeSplat())
            .WithAvalonia()
            .BuildApp();

        builder.ConfigureContainer(new AbpAutofacServiceProviderFactory(containerBuilder));
        builder.Services.AddObjectAccessor(containerBuilder);

        builder.Services.AddSingleton(appPaths);
        builder.Services.AddSerilog(
            (sp, loggerConfiguration) =>
                loggerConfiguration
                    .ReadFrom.Configuration(builder.Configuration)
                    .ReadFrom.Services(sp)
        );

        // ABP registers AuthSessionMonitor as an IHostedService here. Avalonia's hosted
        // service blocks in StartAsync for the UI lifetime, so application hosted services
        // must be registered before ConfigureAvalonia() to actually start.
        builder.Services.AddApplication<DocketModule>();

        builder
            .ConfigureAvalonia(avaloniaBuilder =>
                avaloniaBuilder
                    .UseApplication(typeof(App))
                    .UseWindow(typeof(MainWindow))
                    .ConfigureAppBuilder(appBuilder =>
                        appBuilder
                            .UsePlatformDetect()
                            .UseHotReload()
                            .WithDeveloperTools()
                            .LogToTrace()
                    )
            )
            .UseAvaloniaLifetime(ShutdownMode.OnMainWindowClose);

        return builder;
    }

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
    {
        return AppBuilder
            .Configure<Application>()
            .UsePlatformDetect()
#if DEBUG
            .WithDeveloperTools()
#endif
            .WithInterFont()
            .LogToTrace()
            .UseReactiveUI(_ => { });
    }
}
