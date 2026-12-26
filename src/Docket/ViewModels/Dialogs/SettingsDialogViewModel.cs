using System.Globalization;
using Alder.Avalonia.Controls;
using Configuration.Writable;
using Docket.Settings;
using Jeek.Avalonia.Localization;
using Microsoft.Extensions.DependencyInjection;
using ReactiveUI;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Disposables;
using ReactiveUI.Primitives.Extensions;
using ReactiveUI.SourceGenerators;

namespace Docket.ViewModels.Dialogs;

public partial class SettingsDialogViewModel : DialogViewModel
{
    private readonly ThemeService _themeService;

    public IReadOnlyList<string> Languages { get; } = Localizer.Languages;

    [Reactive]
    public partial string Language { get; set; }

    public AlderUserThemeMode ThemeMode
    {
        get => _themeService.ThemeMode;
        set => _themeService.SetThemeMode(value);
    }

    public string ThemeModeKey
    {
        get =>
            ThemeMode switch
            {
                AlderUserThemeMode.Light => "light",
                AlderUserThemeMode.Dark => "dark",
                _ => "system",
            };
        set
        {
            var mode = value switch
            {
                "light" => AlderUserThemeMode.Light,
                "dark" => AlderUserThemeMode.Dark,
                "system" => AlderUserThemeMode.System,
                _ => (AlderUserThemeMode?)null,
            };

            if (mode is { } themeMode)
                ThemeMode = themeMode;
        }
    }

    public Func<object?, string?> TextSelector =>
        x => x is string key ? CultureInfo.GetCultureInfo(key).DisplayName : null;

    protected IWritableOptions<AppSettings> AppSettingsOptions =>
        LazyServiceProvider.GetRequiredService<IWritableOptions<AppSettings>>();

    public SettingsDialogViewModel(ThemeService themeService)
    {
        _themeService = themeService;
        Language = Localizer.Language;
    }

    protected override void Bind(MultipleDisposable disposables)
    {
        Language = Localizer.Language;
        _themeService.Subscribe(OnThemeModeChanged).DisposeWith(disposables);

        this.WhenAnyValue(x => x.Language)
            .SubscribeAsync(async value =>
            {
                if (
                    string.IsNullOrWhiteSpace(value)
                    || !Languages.Contains(value)
                    || value == Localizer.Language
                )
                    return;

                Localizer.Language = value;
                await AppSettingsOptions.SaveAsync(settings => settings.Language = value);
            })
            .DisposeWith(disposables);
    }

    private void OnThemeModeChanged(AlderUserThemeMode _)
    {
        this.RaisePropertyChanged(nameof(ThemeMode));
        this.RaisePropertyChanged(nameof(ThemeModeKey));
    }
}
