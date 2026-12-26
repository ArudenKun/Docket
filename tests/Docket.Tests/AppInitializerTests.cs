using Alder.Avalonia.Controls;
using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Docket.Settings;
using Jeek.Avalonia.Localization;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using Volo.Abp.VirtualFileSystem;

namespace Docket.Tests;

public sealed class AppInitializerTests
{
    [AvaloniaFact]
    public void Initialize_applies_saved_language_and_theme_before_views_render()
    {
        var application = Application.Current!;
        var settings = new AppSettings
        {
            Language = "es",
            ThemeMode = AlderUserThemeMode.Dark,
        };
        var options = new RecordingWritableOptions<AppSettings>(settings);
        var themeService = new ThemeService(options, NullLogger<ThemeService>.Instance);
        using var files = new PhysicalFileProvider(FindAssetsDirectory());

        try
        {
            var initializer = new AppInitializer(
                new PhysicalVirtualFileProvider(files),
                Options.Create(settings),
                themeService
            );

            initializer.Initialize(application);

            Assert.Equal("es", Localizer.Language);
            Assert.Equal("Configuración", Localizer.Get("SettingsDialog.Title"));
            Assert.Equal(AlderUserThemeMode.Dark, themeService.ThemeMode);
            Assert.Equal(ThemeVariant.Dark, application.RequestedThemeVariant);
            Assert.Equal(0, options.SaveCount);
        }
        finally
        {
            Localizer.Language = "en";
            application.RequestedThemeVariant = ThemeVariant.Default;
        }
    }

    private static string FindAssetsDirectory()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "src", "Docket", "Assets");
            if (Directory.Exists(candidate))
                return candidate;

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException(
            $"Could not locate the Docket Assets directory from '{AppContext.BaseDirectory}'."
        );
    }

    private sealed class PhysicalVirtualFileProvider(IFileProvider provider)
        : IVirtualFileProvider
    {
        public IFileInfo GetFileInfo(string subpath) => provider.GetFileInfo(subpath);

        public IDirectoryContents GetDirectoryContents(string subpath) =>
            provider.GetDirectoryContents(subpath);

        public IChangeToken Watch(string filter) => provider.Watch(filter);
    }
}
