using AtomUI;
using AtomUI.DesignLanguages.AntDesign;
using AtomUI.Desktop.Controls;
using AtomUI.Fonts.Inter;
using AtomUI.Localization;
using Autofac;
using Autofac.Extensions.DependencyInjection;
using Avalonia;
using Avalonia.Controls;
using Docket.Core;
using Docket.Core.IO;
using Docket.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ReactiveMarbles.Extensions.Hosting.Avalonia;
using ReactiveUI.Avalonia;
using ReactiveUI.Builder;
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
            var builder = Host.CreateApplicationBuilder(args);

            var containerBuilder = new ContainerBuilder();
            var autofacResolver = containerBuilder.UseAutofacDependencyResolver();
            containerBuilder.RegisterInstance(autofacResolver);
            builder.ConfigureContainer(new AbpAutofacServiceProviderFactory(containerBuilder));
            builder.Services.AddObjectAccessor(containerBuilder);

            _ = AppLocator
                .CurrentMutable.CreateReactiveUIBuilder()
                .WithRegistration(static r => r.InitializeSplat())
                .WithAvalonia()
                .BuildApp();

            builder.Services.AddSingleton(appPaths);
            builder.Services.AddSerilog(
                (sp, loggerConfiguration) =>
                    loggerConfiguration
                        .ReadFrom.Configuration(builder.Configuration)
                        .ReadFrom.Services(sp)
            );

            builder
                .ConfigureAvalonia(avaloniaBuilder =>
                    avaloniaBuilder
                        .UseApplication(typeof(App))
                        // .UseWindow(typeof(MainWindow))
                        .ConfigureAppBuilder(appBuilder =>
                            appBuilder
                                .UseAtomUIPlatformDetect()
                                .WithAtomUIDefaultOptions()
                                .WithFontInter()
                                .UseAtomUI(atomBuilder =>
                                    atomBuilder
                                        .WithApplicationId(DocketConsts.Name)
                                        .UseLanguages(LanguageTags.EnUS, [LanguageTags.EnUS])
                                        .UseDesktopControls()
                                        .UseDesktopDataGrid()
                                        .UseDesktopExtras()
                                        .UseAntDesign(static ant =>
                                            ant.WithDefaultTheme(AntDesignThemes.DaybreakBlue)
                                        )
                                        .UseMainWindow(async ctx =>
                                        {
                                            ctx.Progress.Report(
                                                new StartupProgress("Loading projects…", 0.3)
                                            );

                                            await Task.Delay(TimeSpan.FromSeconds(3));
                                            ctx.Progress.Report(
                                                new StartupProgress("Preparing workspace…", 0.8)
                                            );
                                            return AppLocator.Current.GetService<MainWindow>()!;
                                        })
                                )
                                .UsePlatformDetect()
                                .WithDeveloperTools()
                                .LogToTrace()
                        )
                )
                .UseAvaloniaLifetime(ShutdownMode.OnMainWindowClose);

            builder.Services.AddApplication<DocketModule>();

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

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder
            .Configure<Application>()
            .UsePlatformDetect()
#if DEBUG
            .WithDeveloperTools()
#endif
            .LogToTrace()
            .UseReactiveUI(_ => { });
}
