using Alder.Avalonia.Controls;
using Configuration.Writable;

namespace Docket.Settings;

[OptionsModel(Id = nameof(AppSettings), Version = 1, SupportMigration = true)]
public partial class AppSettings
{
    public string Language { get; set; } = "en";

    public AlderUserThemeMode ThemeMode { get; set; } = AlderUserThemeMode.System;
}
