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
public class LocalizationInitializer : IAvaloniaService, ISingletonDependency
{
    private readonly IVirtualFileProvider _virtualFileProvider;
    private readonly AppSettings _appSettings;

    public LocalizationInitializer(
        IVirtualFileProvider virtualFileProvider,
        IOptions<AppSettings> appSettings
    )
    {
        _virtualFileProvider = virtualFileProvider;
        _appSettings = appSettings.Value;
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
    }
}
