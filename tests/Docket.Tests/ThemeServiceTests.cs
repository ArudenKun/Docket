using Alder.Avalonia.Controls;
using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Configuration.Writable;
using Docket.Settings;
using Microsoft.Extensions.Logging.Abstractions;

namespace Docket.Tests;

public sealed class ThemeServiceTests
{
    [AvaloniaFact]
    public void Initialize_applies_saved_theme_without_saving()
    {
        var application = Application.Current!;
        var options = new RecordingWritableOptions<AppSettings>(
            new AppSettings { ThemeMode = AlderUserThemeMode.Dark }
        );
        var service = new ThemeService(options, NullLogger<ThemeService>.Instance);

        try
        {
            service.Initialize(application);

            Assert.Equal(AlderUserThemeMode.Dark, service.ThemeMode);
            Assert.Equal(ThemeVariant.Dark, application.RequestedThemeVariant);
            Assert.Equal(0, options.SaveCount);
        }
        finally
        {
            application.RequestedThemeVariant = ThemeVariant.Default;
        }
    }

    [AvaloniaFact]
    public async Task SetThemeMode_applies_notifies_and_persists()
    {
        var application = Application.Current!;
        var options = new RecordingWritableOptions<AppSettings>(new AppSettings());
        var service = new ThemeService(options, NullLogger<ThemeService>.Instance);
        service.Initialize(application);
        var changes = new List<AlderUserThemeMode>();
        using var subscription = service.Subscribe(changes.Add);

        try
        {
            service.SetThemeMode(AlderUserThemeMode.Dark);
            service.SetThemeMode(AlderUserThemeMode.Dark);

            Assert.Equal(AlderUserThemeMode.Dark, service.ThemeMode);
            Assert.Equal(ThemeVariant.Dark, application.RequestedThemeVariant);
            Assert.Equal([AlderUserThemeMode.Dark], changes);
            await TestWait.UntilAsync(
                () =>
                    options.SaveCount == 1
                    && options.CurrentValue.ThemeMode == AlderUserThemeMode.Dark,
                "theme mode saved"
            );

            subscription.Dispose();
            service.SetThemeMode(AlderUserThemeMode.Light);

            Assert.Equal([AlderUserThemeMode.Dark], changes);
            Assert.Equal(ThemeVariant.Light, application.RequestedThemeVariant);
        }
        finally
        {
            application.RequestedThemeVariant = ThemeVariant.Default;
        }
    }

    [AvaloniaFact]
    public async Task Rapid_changes_are_serialized_and_latest_mode_wins()
    {
        var application = Application.Current!;
        var options = new BlockingWritableOptions();
        var service = new ThemeService(options, NullLogger<ThemeService>.Instance);
        service.Initialize(application);

        try
        {
            service.SetThemeMode(AlderUserThemeMode.Light);
            await options.FirstSaveStarted.WaitAsync(TimeSpan.FromSeconds(5));

            service.SetThemeMode(AlderUserThemeMode.Dark);
            service.SetThemeMode(AlderUserThemeMode.System);

            Assert.Equal(AlderUserThemeMode.System, service.ThemeMode);
            Assert.Equal(ThemeVariant.Default, application.RequestedThemeVariant);

            options.ReleaseFirstSave();

            await TestWait.UntilAsync(
                () =>
                    options.SaveCount >= 2
                    && options.CurrentValue.ThemeMode == AlderUserThemeMode.System,
                "latest theme mode saved"
            );
            await Task.Delay(50);

            Assert.Equal(AlderUserThemeMode.System, options.CurrentValue.ThemeMode);
            Assert.Equal(AlderUserThemeMode.System, service.ThemeMode);
        }
        finally
        {
            application.RequestedThemeVariant = ThemeVariant.Default;
        }
    }

    private sealed class BlockingWritableOptions : IWritableOptions<AppSettings>
    {
        private readonly TaskCompletionSource _firstSaveStarted = new(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        private readonly TaskCompletionSource _releaseFirstSave = new(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        private readonly Lock _gate = new();
        private AppSettings _currentValue = new();
        private int _saveCount;

        public Task FirstSaveStarted => _firstSaveStarted.Task;

        public AppSettings CurrentValue
        {
            get
            {
                lock (_gate)
                    return _currentValue;
            }
        }

        public int SaveCount => Volatile.Read(ref _saveCount);

        public IOptionsConfigurationInfo ConfigurationInfo => throw new NotSupportedException();

        public void ReleaseFirstSave() => _releaseFirstSave.TrySetResult();

        public ConfigureSession<AppSettings> BeginConfigure() =>
            throw new NotSupportedException();

        public IDisposable OnChange(Action<AppSettings> listener) => NoopDisposable.Instance;

        public IDisposable OnChange(Action<AppSettings, string?> listener) =>
            NoopDisposable.Instance;

        public async Task SaveAsync(
            AppSettings newConfig,
            CancellationToken cancellationToken = default
        )
        {
            await SaveAsync(_ => { }, cancellationToken);
        }

        public async Task SaveAsync(
            Action<AppSettings> configUpdater,
            CancellationToken cancellationToken = default
        )
        {
            var saveNumber = Interlocked.Increment(ref _saveCount);
            if (saveNumber == 1)
            {
                _firstSaveStarted.TrySetResult();
                await _releaseFirstSave.Task;
            }

            lock (_gate)
                configUpdater(_currentValue);
        }

        public Task SaveAsync(
            Func<AppSettings, Task> configUpdater,
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();

        private sealed class NoopDisposable : IDisposable
        {
            public static readonly NoopDisposable Instance = new();

            public void Dispose() { }
        }
    }
}
