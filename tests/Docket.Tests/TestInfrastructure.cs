using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Windows.Input;
using AsyncNavigation.Abstractions;
using AsyncNavigation.Core;
using Avalonia.Threading;
using Configuration.Writable;
using Docket.Authentication;
using Docket.Core.PocketBase;
using Docket.Navigation.Regions;
using Docket.Tasks;
using Docket.ViewModels;
using Docket.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using PocketBase.SDK;
using PocketBase.SDK.Abstractions;
using Volo.Abp.DependencyInjection;

namespace Docket.Tests;

public static class TestTime
{
    public static readonly DateTimeOffset Origin = new(2030, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public static FakeTimeProvider CreateClock() => new(Origin);
}

public static class TestJwt
{
    public static string Create(DateTimeOffset expiresAt, string collectionId, string type = "auth")
    {
        static string Base64Url(byte[] bytes) =>
            Convert
                .ToBase64String(bytes)
                .TrimEnd('=')
                .Replace('+', '-')
                .Replace('/', '_');

        var header = Base64Url(Encoding.UTF8.GetBytes("{\"alg\":\"HS256\",\"typ\":\"JWT\"}"));
        var payload = Base64Url(
            Encoding.UTF8.GetBytes(
                JsonSerializer.Serialize(
                    new
                    {
                        exp = expiresAt.ToUnixTimeSeconds(),
                        type,
                        collectionId,
                    }
                )
            )
        );
        return $"{header}.{payload}.signature";
    }

    public static RecordModel CreateRecord(
        string id,
        string collectionName,
        string? collectionId = null,
        string? email = null
    )
    {
        collectionId ??= GetCollectionId(collectionName);
        var json = JsonSerializer.Serialize(
            new
            {
                id,
                collectionId,
                collectionName,
                email = email ?? $"{id}@example.com",
            }
        );
        using var document = JsonDocument.Parse(json);
        return RecordModel.FromJson(document.RootElement.Clone())!;
    }

    public static JsonElement AuthResponse(string token, string id, string collectionName)
    {
        var json = JsonSerializer.Serialize(
            new
            {
                token,
                record = new
                {
                    id,
                    collectionId = GetCollectionId(collectionName),
                    collectionName,
                    email = $"{id}@example.com",
                },
            }
        );
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    public static string GetCollectionId(string collectionName) =>
        collectionName == PocketBaseCollections.System.SuperUsers
            ? AuthStore.SuperusersCollectionId
            : "users_collection_id";

    public static string SaveSession(
        AuthStore store,
        AuthPrincipalKind kind,
        DateTimeOffset expiresAt,
        string? id = null
    )
    {
        var collectionName =
            kind == AuthPrincipalKind.SuperUser
                ? PocketBaseCollections.System.SuperUsers
                : PocketBaseCollections.Users;
        id ??= kind == AuthPrincipalKind.SuperUser ? "admin1" : "user1";
        var token = Create(expiresAt, GetCollectionId(collectionName));
        store.Save(token, CreateRecord(id, collectionName));
        return token;
    }
}

public sealed class TestLogCollector
{
    private readonly ConcurrentQueue<string> _entries = new();

    public void Add(string entry) => _entries.Enqueue(entry);

    public void Clear()
    {
        while (_entries.TryDequeue(out _)) { }
    }

    public string[] Snapshot() => _entries.ToArray();

    public bool Contains(string value) =>
        _entries.Any(entry => entry.Contains(value, StringComparison.Ordinal));

    public TestLogger<T> CreateLogger<T>() => new(this);

    public ILoggerProvider CreateProvider() => new TestLoggerProvider(this);
}

public sealed class TestLogger<T>(TestLogCollector collector) : ILogger<T>
{
    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter
    )
    {
        var line =
            $"[{logLevel}] {typeof(T).Name}: {formatter(state, exception)}"
            + (exception is null ? string.Empty : $" {exception}");
        collector.Add(line);
    }
}

public sealed class TestLoggerProvider(TestLogCollector collector) : ILoggerProvider
{
    public ILogger CreateLogger(string categoryName) => new CategoryLogger(categoryName, collector);

    public void Dispose() { }

    private sealed class CategoryLogger(string category, TestLogCollector collector) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        )
        {
            var line =
                $"[{logLevel}] {category}: {formatter(state, exception)}"
                + (exception is null ? string.Empty : $" {exception}");
            collector.Add(line);
        }
    }
}

public sealed class TestServices : IDisposable
{
    private readonly ServiceProvider _provider;

    public TestServices(IRegionManager regionManager, TestLogCollector logs)
    {
        var services = new ServiceCollection();
        services.AddSingleton(regionManager);
        services.AddLogging(builder =>
        {
            builder.ClearProviders();
            builder.AddProvider(logs.CreateProvider());
            builder.SetMinimumLevel(LogLevel.Trace);
        });
        _provider = services.BuildServiceProvider();
        LazyServiceProvider = new TransientCachedServiceProvider(_provider);
    }

    public ITransientCachedServiceProvider LazyServiceProvider { get; }

    public void Dispose() => _provider.Dispose();
}

public class RecordingRegionProxy : DispatchProxy, ICurrentViewProvider
{
    private readonly Lock _gate = new();
    private readonly List<string> _navigations = new();
    private int _navigateCount;

    public int NavigateCount
    {
        get
        {
            lock (_gate)
                return _navigateCount;
        }
    }

    public IReadOnlyList<string> Navigations
    {
        get
        {
            lock (_gate)
                return _navigations.ToArray();
        }
    }

    public NavigationResult? ForcedNavigationResult { get; set; }

    public Func<string, Task<NavigationResult>>? NavigationHandler { get; set; }

    public ViewId? CurrentViewId { get; set; }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod is null)
            return null;

        if (targetMethod.Name == "TryGetRegion")
        {
            if (CurrentViewId is not null)
            {
                args![1] = this;
                return true;
            }

            args![1] = null;
            return false;
        }

        if (targetMethod.Name == "TryRemoveRegion")
        {
            args![1] = null;
            return false;
        }

        if (targetMethod.Name == "get_Regions")
            return new Dictionary<string, IRegion>();

        if (targetMethod.Name == "RequestNavigateAsync")
        {
            var viewName = args is { Length: > 1 } ? args[1]?.ToString() ?? string.Empty : string.Empty;
            lock (_gate)
            {
                _navigateCount++;
                _navigations.Add(viewName);
            }

            if (ForcedNavigationResult is { } forced)
            {
                ForcedNavigationResult = null;
                return Task.FromResult(forced);
            }

            if (NavigationHandler is { } handler)
                return handler(viewName);

            return Task.FromResult(NavigationResult.Success(TimeSpan.Zero));
        }

        if (targetMethod.Name == "RequestPathNavigateAsync")
        {
            var path = args is { Length: > 0 } ? args[0]?.ToString() ?? string.Empty : string.Empty;
            lock (_gate)
            {
                _navigateCount++;
                _navigations.Add(path);
            }
            return Task.FromResult(NavigationResult.Success(TimeSpan.Zero));
        }

        if (targetMethod.ReturnType == typeof(Task<bool>))
            return Task.FromResult(false);

        if (targetMethod.ReturnType == typeof(Task<NavigationResult>))
            return Task.FromResult(NavigationResult.Success(TimeSpan.Zero));

        if (targetMethod.ReturnType == typeof(void))
            return null;

        return targetMethod.ReturnType.IsValueType
            ? Activator.CreateInstance(targetMethod.ReturnType)
            : null;
    }
}

public static class RegionManagerFactory
{
    public static (IRegionManager Manager, RecordingRegionProxy Proxy) Create()
    {
        var manager = DispatchProxy.Create<IRegionManager, RecordingRegionProxy>();
        return (manager, (RecordingRegionProxy)(object)manager);
    }
}

public sealed class FakePocketBaseTransport : IPocketBaseTransport
{
    private int _callCount;
    private readonly ConcurrentQueue<string> _requestPaths = new();

    public IAuthStore AuthStore { get; set; } = new AuthStore();

    public int CallCount => Volatile.Read(ref _callCount);

    public IReadOnlyList<string> RequestPaths => _requestPaths.ToArray();

    public Func<string, SendOptions?, CancellationToken, Task<JsonElement>> Handler { get; set; } =
        (_, _, _) => throw new InvalidOperationException("No transport handler configured.");

    public string BuildUrl(string path) => "http://localhost" + path;

    public Task<JsonElement> SendAsync(
        string path,
        SendOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        Interlocked.Increment(ref _callCount);
        _requestPaths.Enqueue(path);
        return Handler(path, options, cancellationToken);
    }

    public Task<T?> SendAsync<T>(
        string path,
        SendOptions? options = null,
        CancellationToken cancellationToken = default
    ) => throw new NotSupportedException();
}

public sealed class RegionProvider(IRegionManager regionManager) : IServiceProvider
{
    public object? GetService(Type serviceType) =>
        serviceType == typeof(IRegionManager) ? regionManager : null;
}

public sealed class AuthTestEnvironment : IAsyncDisposable
{
    private AuthTestEnvironment(
        AuthStore store,
        FakePocketBaseTransport transport,
        PocketBaseClient client,
        IRegionManager regionManager,
        RecordingRegionProxy regionProxy,
        AuthNavigationService navigationService,
        UserActivityMonitor activity,
        AuthSessionMonitor monitor,
        TestLogCollector logs,
        FakeTimeProvider clock
    )
    {
        Store = store;
        Transport = transport;
        Client = client;
        RegionManager = regionManager;
        RegionProxy = regionProxy;
        NavigationService = navigationService;
        Activity = activity;
        Monitor = monitor;
        Logs = logs;
        Clock = clock;
    }

    public AuthStore Store { get; }
    public FakePocketBaseTransport Transport { get; }
    public PocketBaseClient Client { get; }
    public IRegionManager RegionManager { get; }
    public RecordingRegionProxy RegionProxy { get; }
    public AuthNavigationService NavigationService { get; }
    public UserActivityMonitor Activity { get; }
    public AuthSessionMonitor Monitor { get; }
    public TestLogCollector Logs { get; }
    public FakeTimeProvider Clock { get; }

    public static AuthTestEnvironment Create(
        AuthStore? store = null,
        Action<FakePocketBaseTransport>? configureTransport = null,
        AuthSessionOptions? options = null,
        FakeTimeProvider? clock = null
    )
    {
        store ??= new AuthStore();
        clock ??= TestTime.CreateClock();
        var transport = new FakePocketBaseTransport { AuthStore = store };
        configureTransport?.Invoke(transport);
        var client = new PocketBaseClient(
            transport,
            new PocketBaseOptions { BaseUrl = "http://localhost" }
        );
        var (regionManager, regionProxy) = RegionManagerFactory.Create();
        var logs = new TestLogCollector();
        var navigation = new AuthNavigationService(
            new RegionProvider(regionManager),
            logs.CreateLogger<AuthNavigationService>()
        );
        var activity = new UserActivityMonitor(clock);
        var authService = new AuthService(client, logs.CreateLogger<AuthService>());
        var monitor = new AuthSessionMonitor(
            authService,
            activity,
            navigation,
            Options.Create(options ?? MonitorOptions.Create()),
            clock,
            logs.CreateLogger<AuthSessionMonitor>()
        );
        return new AuthTestEnvironment(
            store,
            transport,
            client,
            regionManager,
            regionProxy,
            navigation,
            activity,
            monitor,
            logs,
            clock
        );
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await Monitor.StopAsync(CancellationToken.None);
        }
        finally
        {
            Monitor.Dispose();
        }
    }

    public void StopAndDispose()
    {
        try
        {
            TestWait.WaitTask(Monitor.StopAsync(CancellationToken.None), "monitor stop");
        }
        finally
        {
            Monitor.Dispose();
        }
    }
}

public static class MonitorOptions
{
    public static AuthSessionOptions Create(
        TimeSpan? checkInterval = null,
        TimeSpan? retry = null,
        TimeSpan? maxRetry = null,
        TimeSpan? idle = null,
        TimeSpan? refreshWindow = null,
        TimeSpan? activityWindow = null
    ) =>
        new()
        {
            CheckInterval = checkInterval ?? TimeSpan.FromMinutes(1),
            InitialRefreshRetryDelay = retry ?? TimeSpan.FromMinutes(1),
            MaxRefreshRetryDelay = maxRetry ?? TimeSpan.FromMinutes(8),
            IdleTimeout = idle ?? TimeSpan.FromHours(2),
            RefreshWindow = refreshWindow ?? TimeSpan.FromMinutes(5),
            ActivityWindow = activityWindow ?? TimeSpan.FromMinutes(2),
        };
}

public static class TestWait
{
    public static void Pump()
    {
        if (Dispatcher.UIThread.CheckAccess())
            Dispatcher.UIThread.RunJobs();
    }

    public static void WaitUntil(
        Func<bool> condition,
        string description,
        int timeoutMs = 5000
    )
    {
        var start = Stopwatch.GetTimestamp();
        while (!condition())
        {
            Pump();
            if (Stopwatch.GetElapsedTime(start).TotalMilliseconds > timeoutMs)
                throw new TimeoutException($"Timed out waiting for: {description}");
            Thread.Sleep(5);
        }

        Pump();
    }

    public static void WaitTask(Task task, string description, int timeoutMs = 5000)
    {
        WaitUntil(() => task.IsCompleted, description, timeoutMs);
        task.GetAwaiter().GetResult();
    }

    public static void WaitTime(int milliseconds)
    {
        var start = Stopwatch.GetTimestamp();
        while (Stopwatch.GetElapsedTime(start).TotalMilliseconds < milliseconds)
        {
            Pump();
            Thread.Sleep(5);
        }

        Pump();
    }

    public static async Task UntilAsync(
        Func<bool> condition,
        string description,
        int timeoutMs = 5000
    )
    {
        var start = Stopwatch.GetTimestamp();
        while (!condition())
        {
            if (Stopwatch.GetElapsedTime(start).TotalMilliseconds > timeoutMs)
                throw new TimeoutException($"Timed out waiting for: {description}");
            await Task.Delay(10);
        }
    }
}

public static class LoginTestHelper
{
    public static Task InvokeLoginAsync(LoginViewModel viewModel)
    {
        var method =
            typeof(LoginViewModel).GetMethod(
                "Login",
                BindingFlags.Instance | BindingFlags.NonPublic
            ) ?? throw new InvalidOperationException("Login method was not found.");
        return (Task)(method.Invoke(viewModel, null) ?? throw new InvalidOperationException("Login returned null."));
    }

    public static bool CanExecuteLogin(LoginViewModel viewModel) =>
        ((ICommand)viewModel.LoginCommand).CanExecute(null);

    public static bool HasPropertyError(
        LoginViewModel viewModel,
        string propertyName,
        string message
    ) =>
        viewModel
            .GetErrors(propertyName)
            .Cast<string>()
            .Contains(message, StringComparer.Ordinal);
}

public sealed class TestViewModel : ViewModel
{
    public Task<(bool Success, T? Value)> TryBusyAsync<T>(
        Func<CancellationToken, Task<T>> operation,
        string busyText = "",
        BusyMode mode = BusyMode.CancelPrevious,
        bool showException = true,
        bool shouldCatch = true,
        CancellationToken cancellationToken = default
    ) => TrySetBusyAsync(operation, busyText, mode, showException, shouldCatch, cancellationToken);

    public Task RunBusyAsync(
        Func<CancellationToken, Task> operation,
        string busyText = "",
        BusyMode mode = BusyMode.CancelPrevious,
        bool showException = true,
        bool shouldCatch = true,
        CancellationToken cancellationToken = default
    ) => SetBusyAsync(operation, busyText, mode, showException, shouldCatch, cancellationToken);

    public void CancelBusyForTest() => CancelBusy();

    public ValueTask<bool> ValidateNowAsync() => ValidateViewModelAsync();
}

public sealed class RecordingWritableOptions<T>(T value) : IWritableOptions<T>
    where T : class, new()
{
    private readonly Lock _gate = new();
    private T _currentValue = value;
    private int _saveCount;

    public T CurrentValue
    {
        get
        {
            lock (_gate)
                return _currentValue;
        }
    }

    public IOptionsConfigurationInfo ConfigurationInfo => throw new NotSupportedException();

    public int SaveCount => Volatile.Read(ref _saveCount);

    public ConfigureSession<T> BeginConfigure() => throw new NotSupportedException();

    public IDisposable OnChange(Action<T> listener) => NoopDisposable.Instance;

    public IDisposable OnChange(Action<T, string?> listener) => NoopDisposable.Instance;

    public Task SaveAsync(T newConfig, CancellationToken cancellationToken = default)
    {
        lock (_gate)
            _currentValue = newConfig;
        Interlocked.Increment(ref _saveCount);
        return Task.CompletedTask;
    }

    public Task SaveAsync(Action<T> configUpdater, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            configUpdater(_currentValue);
            Interlocked.Increment(ref _saveCount);
        }

        return Task.CompletedTask;
    }

    public Task SaveAsync(Func<T, Task> configUpdater, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _saveCount);
        return configUpdater(CurrentValue);
    }

    private sealed class NoopDisposable : IDisposable
    {
        public static readonly NoopDisposable Instance = new();

        public void Dispose() { }
    }
}
