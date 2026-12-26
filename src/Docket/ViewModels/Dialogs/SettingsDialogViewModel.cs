using System.Globalization;
using Alder.Avalonia.Controls;
using Avalonia;
using Configuration.Writable;
using Docket.Framework;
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
    private AlderUserThemeMode _themeMode = AlderUserThemeMode.System;

    public IReadOnlyList<string> Languages { get; } = Localizer.Languages;

    [Reactive]
    public partial string Language { get; set; }

    public AlderUserThemeMode ThemeMode
    {
        get => _themeMode;
        set
        {
            if (_themeMode == value)
                return;

            _themeMode = value;
            this.RaisePropertyChanged();
            this.RaisePropertyChanged(nameof(ThemeModeKey));
        }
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

    public SettingsDialogViewModel()
    {
        Language = Localizer.Language;
    }

    protected override void Bind(MultipleDisposable disposables)
    {
        var currentSettings = AppSettingsOptions.CurrentValue;
        Language = Localizer.Language;
        ThemeMode = currentSettings.ThemeMode;
        ApplyThemeMode(ThemeMode);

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

        this.WhenAnyValue(x => x.ThemeMode)
            .SubscribeAsync(async mode =>
            {
                if (mode == AppSettingsOptions.CurrentValue.ThemeMode)
                    return;

                ApplyThemeMode(mode);
                await AppSettingsOptions.SaveAsync(settings => settings.ThemeMode = mode);
            })
            .DisposeWith(disposables);
    }

    private static void ApplyThemeMode(AlderUserThemeMode mode)
    {
        if (Application.Current is { } application)
            application.RequestedThemeVariant = mode.ToThemeVariant();
    }
}
