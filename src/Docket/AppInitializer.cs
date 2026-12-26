using Avalonia;
using Docket.Settings;
using Jeek.Avalonia.Localization;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using ReactiveUI.Hosting.Extensions.Avalonia;
using Volo.Abp.DependencyInjection;
using Volo.Abp.VirtualFileSystem;

namespace Docket;

[ExposeServices(typeof(IAvaloniaService))]
public class AppInitializer : IAvaloniaService, ISingletonDependency
{
    private readonly IVirtualFileProvider _virtualFileProvider;
    private readonly AppSettings _appSettings;
    private readonly ThemeService _themeService;

    public AppInitializer(
        IVirtualFileProvider virtualFileProvider,
        IOptions<AppSettings> appSettings,
        ThemeService themeService
    )
    {
        _virtualFileProvider = virtualFileProvider;
        _appSettings = appSettings.Value;
        _themeService = themeService;
    }

    public void Initialize(Application application)
    {
        var directoryContents = _virtualFileProvider.GetDirectoryContents("/Localization");
        var languages = directoryContents.ToDictionary<IFileInfo, string, Func<Stream>>(
            content => Path.GetFileNameWithoutExtension(content.Name),
            content => content.CreateReadStream
        );

        Localizer.SetLocalizer(new JsonLocalizer(languages) { FallbackLanguage = "en" });
        Localizer.Language = _appSettings.Language;
        _themeService.Initialize(application);
    }
}
