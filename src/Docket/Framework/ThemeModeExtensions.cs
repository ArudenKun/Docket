using Alder.Avalonia.Controls;
using Avalonia;
using Avalonia.Styling;

namespace Docket.Framework;

public static class ThemeModeExtensions
{
    public static ThemeVariant ToThemeVariant(this AlderUserThemeMode mode) =>
        mode switch
        {
            AlderUserThemeMode.Light => ThemeVariant.Light,
            AlderUserThemeMode.Dark => ThemeVariant.Dark,
            _ => ThemeVariant.Default,
        };
}
