using System.Text.Json;
using Alder.Avalonia.Controls;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Configuration.Writable;
using Docket.Settings;
using Docket.ViewModels.Dialogs;
using Jeek.Avalonia.Localization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Volo.Abp.DependencyInjection;

namespace Docket.Tests;

public sealed class LocalizationTests
{
    [Fact]
    public void Localization_files_have_the_same_key_set()
    {
        var englishKeys = ReadKeys(FindLocalizationFile("en.json"));
        var spanishKeys = ReadKeys(FindLocalizationFile("es.json"));

        Assert.NotEmpty(englishKeys);
        Assert.Equal(englishKeys, spanishKeys);
    }

    [AvaloniaFact]
    public void Localize_binding_updates_when_language_changes_without_view_model_notifications()
    {
        InitializeLocalizer();
        var textBlock = new TextBlock
        {
            DataContext = new LocalizationKeyViewModel(
                LocaleKeys.SideBarTemplate_SearchPlaceholder
            ),
        };
        var extension = new LocalizeExtension(
            new Binding(nameof(LocalizationKeyViewModel.Key))
        );
        var binding = Assert.IsAssignableFrom<BindingBase>(extension.ProvideValue(null!));

        textBlock.Bind(TextBlock.TextProperty, binding);
        Assert.Equal("Search Navigation...", textBlock.Text);

        Localizer.Language = "es";
        TestWait.Pump();

        Assert.Equal("Buscar en la navegación...", textBlock.Text);
    }

    [AvaloniaFact]
    public async Task Changing_language_updates_localizer_and_persists_app_settings()
    {
        InitializeLocalizer();
        var options = new RecordingWritableOptions<AppSettings>(
            new AppSettings { Language = "en" }
        );
        using var provider = CreateProvider(options);
        var viewModel = new SettingsDialogViewModel(CreateThemeService(options))
        {
            LazyServiceProvider = new TransientCachedServiceProvider(provider),
        };
        using var activation = viewModel.Activator.Activate();
        Assert.Equal(0, options.SaveCount);

        viewModel.Language = "es";

        await TestWait.UntilAsync(
            () => options.SaveCount > 0,
            "language settings saved"
        );
        Assert.Equal("es", Localizer.Language);
        Assert.Equal("es", options.CurrentValue.Language);
        Assert.Equal("Configuración", Localizer.Get("SettingsDialog.Title"));

        viewModel.Language = "es";
        viewModel.Language = "en";

        await TestWait.UntilAsync(
            () => options.SaveCount == 2,
            "second language settings saved"
        );
        Assert.Equal("en", Localizer.Language);
        Assert.Equal("en", options.CurrentValue.Language);
    }

    [AvaloniaFact]
    public async Task Theme_mode_is_loaded_from_settings_and_persisted()
    {
        InitializeLocalizer();
        var options = new RecordingWritableOptions<AppSettings>(
            new AppSettings
            {
                Language = "en",
                ThemeMode = AlderUserThemeMode.Dark,
            }
        );
        using var provider = CreateProvider(options);
        var themeService = CreateThemeService(options);
        themeService.Initialize(Application.Current!);
        var viewModel = new SettingsDialogViewModel(themeService)
        {
            LazyServiceProvider = new TransientCachedServiceProvider(provider),
        };
        using var activation = viewModel.Activator.Activate();

        try
        {
            Assert.Equal(0, options.SaveCount);
            Assert.Equal(AlderUserThemeMode.Dark, viewModel.ThemeMode);
            Assert.Equal("dark", viewModel.ThemeModeKey);
            Assert.Equal(ThemeVariant.Dark, Application.Current!.RequestedThemeVariant);

            viewModel.ThemeModeKey = "light";

            await TestWait.UntilAsync(
                () => options.SaveCount == 1,
                "theme settings saved"
            );
            Assert.Equal(AlderUserThemeMode.Light, viewModel.ThemeMode);
            Assert.Equal("light", viewModel.ThemeModeKey);
            Assert.Equal(ThemeVariant.Light, Application.Current.RequestedThemeVariant);
            Assert.Equal(AlderUserThemeMode.Light, options.CurrentValue.ThemeMode);
        }
        finally
        {
            Application.Current!.RequestedThemeVariant = ThemeVariant.Default;
        }
    }

    [AvaloniaFact]
    public async Task Theme_changes_from_service_update_the_open_settings_dialog()
    {
        InitializeLocalizer();
        var options = new RecordingWritableOptions<AppSettings>(new AppSettings());
        using var provider = CreateProvider(options);
        var themeService = CreateThemeService(options);
        themeService.Initialize(Application.Current!);
        var viewModel = new SettingsDialogViewModel(themeService)
        {
            LazyServiceProvider = new TransientCachedServiceProvider(provider),
        };

        try
        {
            using var activation = viewModel.Activator.Activate();

            themeService.SetThemeMode(AlderUserThemeMode.Dark);

            Assert.Equal(AlderUserThemeMode.Dark, viewModel.ThemeMode);
            Assert.Equal("dark", viewModel.ThemeModeKey);
            Assert.Equal(ThemeVariant.Dark, Application.Current!.RequestedThemeVariant);
            await TestWait.UntilAsync(
                () => options.SaveCount == 1,
                "theme settings saved from service"
            );
            Assert.Equal(AlderUserThemeMode.Dark, options.CurrentValue.ThemeMode);
        }
        finally
        {
            Application.Current!.RequestedThemeVariant = ThemeVariant.Default;
        }
    }

    [AvaloniaFact]
    public async Task Changing_language_ignores_unknown_languages()
    {
        InitializeLocalizer();
        var options = new RecordingWritableOptions<AppSettings>(
            new AppSettings { Language = "en" }
        );
        using var provider = CreateProvider(options);
        var viewModel = new SettingsDialogViewModel(CreateThemeService(options))
        {
            LazyServiceProvider = new TransientCachedServiceProvider(provider),
        };
        using var activation = viewModel.Activator.Activate();

        viewModel.Language = "unknown";

        await Task.Yield();
        Assert.Equal(0, options.SaveCount);
        Assert.Equal("en", Localizer.Language);
    }

    private static ServiceProvider CreateProvider(IWritableOptions<AppSettings> options)
    {
        var services = new ServiceCollection();
        services.AddSingleton(options);
        return services.BuildServiceProvider();
    }

    private static ThemeService CreateThemeService(IWritableOptions<AppSettings> options) =>
        new(options, NullLogger<ThemeService>.Instance);

    private static void InitializeLocalizer()
    {
        var localizationDirectory = Path.GetDirectoryName(FindLocalizationFile("en.json"))!;
        var languages = new Dictionary<string, Func<Stream>>
        {
            ["en"] = () => OpenRead(Path.Combine(localizationDirectory, "en.json")),
            ["es"] = () => OpenRead(Path.Combine(localizationDirectory, "es.json")),
        };

        Localizer.SetLocalizer(new JsonLocalizer(languages) { FallbackLanguage = "en" });
        Localizer.Language = "en";
    }

    private static Stream OpenRead(string path)
    {
        var bytes = File.ReadAllBytes(path);
        return new MemoryStream(bytes, writable: false);
    }

    private static string FindLocalizationFile(string fileName)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(
                directory.FullName,
                "src",
                "Docket",
                "Assets",
                "Localization",
                fileName
            );
            if (File.Exists(candidate))
                return candidate;

            directory = directory.Parent;
        }

        throw new FileNotFoundException(
            $"Could not locate localization file '{fileName}' from '{AppContext.BaseDirectory}'."
        );
    }

    private static SortedSet<string> ReadKeys(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var keys = new SortedSet<string>(StringComparer.Ordinal);
        AddKeys(document.RootElement, prefix: null, keys);
        return keys;
    }

    private static void AddKeys(JsonElement element, string? prefix, ISet<string> keys)
    {
        foreach (var property in element.EnumerateObject())
        {
            var key = prefix is null ? property.Name : $"{prefix}.{property.Name}";
            if (property.Value.ValueKind is JsonValueKind.Object)
                AddKeys(property.Value, key, keys);
            else
                keys.Add(key);
        }
    }

    private sealed record LocalizationKeyViewModel(string Key);
}
