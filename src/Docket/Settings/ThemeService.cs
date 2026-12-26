using Alder.Avalonia.Controls;
using Avalonia;
using Configuration.Writable;
using Docket.Framework;
using Microsoft.Extensions.Logging;
using ReactiveUI.Primitives.Disposables;
using Volo.Abp.DependencyInjection;

namespace Docket.Settings;

public sealed class ThemeService : ISingletonDependency
{
    private readonly IWritableOptions<AppSettings> _appSettings;
    private readonly ILogger<ThemeService> _logger;
    private readonly SemaphoreSlim _saveGate = new(1, 1);
    private Application? _application;
    private volatile AlderUserThemeMode _themeMode;

    public ThemeService(IWritableOptions<AppSettings> appSettings, ILogger<ThemeService> logger)
    {
        _appSettings = appSettings;
        _logger = logger;
        _themeMode = appSettings.CurrentValue.ThemeMode;
    }

    public AlderUserThemeMode ThemeMode => _themeMode;

    public event Action<AlderUserThemeMode>? ThemeModeChanged;

    public void Initialize(Application application)
    {
        _application = application;
        _themeMode = _appSettings.CurrentValue.ThemeMode;
        ApplyThemeMode();
    }

    public void SetThemeMode(AlderUserThemeMode mode)
    {
        if (_themeMode == mode)
            return;

        _themeMode = mode;
        ApplyThemeMode();
        ThemeModeChanged?.Invoke(mode);
        _ = PersistThemeModeAsync();
    }

    public IDisposable Subscribe(Action<AlderUserThemeMode> listener)
    {
        ArgumentNullException.ThrowIfNull(listener);

        ThemeModeChanged += listener;
        return Scope.Create(() => ThemeModeChanged -= listener);
    }

    private void ApplyThemeMode()
    {
        if ((_application ?? Application.Current) is { } application)
            application.RequestedThemeVariant = _themeMode.ToThemeVariant();
    }

    private async Task PersistThemeModeAsync()
    {
        await _saveGate.WaitAsync();
        try
        {
            var mode = _themeMode;
            if (mode == _appSettings.CurrentValue.ThemeMode)
                return;

            await _appSettings.SaveAsync(settings => settings.ThemeMode = mode);
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Failed to persist theme mode {ThemeMode}", _themeMode);
        }
        finally
        {
            _saveGate.Release();
        }
    }
}
