using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Docket.Core.PocketBase.Models;
using Docket.Core.PocketBase.Schema;
using PocketBase.SDK;
using PocketBase.SDK.Abstractions;

namespace Docket.Core.Tests.Integration;

public sealed class PocketBaseServerFixture : IAsyncLifetime
{
    private const string SuperuserEmail = "tests@example.com";
    private const string SuperuserPassword = "TestPass123!";
    private const string UserEmail = "user@example.com";
    private const string UserPassword = "TestPass123!";

    private readonly List<string> _logs = [];
    private readonly Lock _logsGate = new();
    private readonly HttpClient _healthClient = new() { Timeout = TimeSpan.FromSeconds(1) };

    private Process? _process;
    private string? _testRoot;
    private string _baseUrl = string.Empty;

    public string BaseUrl => _baseUrl;

    public async ValueTask InitializeAsync()
    {
        var executable = FindPocketBaseExecutable();
        _testRoot = Path.Combine(
            Path.GetTempPath(),
            "docket-pocketbase-tests",
            Guid.NewGuid().ToString("N")
        );
        var dataDirectory = Path.Combine(_testRoot, "data");
        var migrationsDirectory = Path.Combine(_testRoot, "migrations");
        Directory.CreateDirectory(dataDirectory);
        Directory.CreateDirectory(migrationsDirectory);

        var port = GetFreePort();
        _baseUrl = $"http://127.0.0.1:{port}";

        try
        {
            await CreateSuperuserAsync(executable, dataDirectory, migrationsDirectory)
                .ConfigureAwait(false);
            StartServer(executable, dataDirectory, migrationsDirectory, port);
            await WaitForHealthAsync(TimeSpan.FromSeconds(20)).ConfigureAwait(false);
            await CreateSchemaAsync().ConfigureAwait(false);
        }
        catch
        {
            CleanupProcess();
            DeleteTestRoot();
            throw;
        }
    }

    public ValueTask DisposeAsync()
    {
        CleanupProcess();
        _healthClient.Dispose();
        DeleteTestRoot();
        return ValueTask.CompletedTask;
    }

    public async Task<PocketBaseClient> CreateClientAsync(
        CancellationToken cancellationToken = default
    )
    {
        var client = PocketBaseClient.Create(new PocketBaseOptions { BaseUrl = _baseUrl });
        await client
            .Collection("_superusers")
            .AuthWithPasswordAsync(
                SuperuserEmail,
                SuperuserPassword,
                cancellationToken: cancellationToken
            )
            .ConfigureAwait(false);
        return client;
    }

    public async Task<PocketBaseClient> CreateUserClientAsync(
        CancellationToken cancellationToken = default
    )
    {
        var client = PocketBaseClient.Create(new PocketBaseOptions { BaseUrl = _baseUrl });
        await client
            .Collection("users")
            .AuthWithPasswordAsync(
                UserEmail,
                UserPassword,
                cancellationToken: cancellationToken
            )
            .ConfigureAwait(false);
        return client;
    }

    public async Task ResetDataAsync(CancellationToken cancellationToken = default)
    {
        var client = await CreateClientAsync(cancellationToken).ConfigureAwait(false);
        await client
            .Collections.TruncateAsync("tasks", cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        await client
            .Collections.TruncateAsync("lanes", cancellationToken: cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task CreateSuperuserAsync(
        string executable,
        string dataDirectory,
        string migrationsDirectory
    )
    {
        using var process = StartProcess(
            executable,
            [
                "superuser",
                "upsert",
                SuperuserEmail,
                SuperuserPassword,
                $"--dir={dataDirectory}",
                $"--migrationsDir={migrationsDirectory}",
            ]
        );

        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(false);

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Failed to create PocketBase superuser (exit {process.ExitCode}).\n"
                    + $"stdout:\n{await stdout.ConfigureAwait(false)}\n"
                    + $"stderr:\n{await stderr.ConfigureAwait(false)}"
            );
        }

        await stdout.ConfigureAwait(false);
        await stderr.ConfigureAwait(false);
    }

    private void StartServer(
        string executable,
        string dataDirectory,
        string migrationsDirectory,
        int port
    )
    {
        _process = StartProcess(
            executable,
            [
                "serve",
                $"--http=127.0.0.1:{port}",
                $"--dir={dataDirectory}",
                $"--migrationsDir={migrationsDirectory}",
                "--automigrate=false",
            ]
        );

        _process.OutputDataReceived += (_, args) => AppendLog("out", args.Data);
        _process.ErrorDataReceived += (_, args) => AppendLog("err", args.Data);
        _process.BeginOutputReadLine();
        _process.BeginErrorReadLine();
    }

    private static Process StartProcess(string executable, IEnumerable<string> arguments)
    {
        var startInfo = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        foreach (var argument in arguments)
            startInfo.ArgumentList.Add(argument);

        return Process.Start(startInfo)
            ?? throw new InvalidOperationException($"Failed to start '{executable}'.");
    }

    private async Task WaitForHealthAsync(TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        Exception? lastError = null;

        while (DateTime.UtcNow < deadline)
        {
            if (_process is { HasExited: true })
            {
                throw new InvalidOperationException(
                    $"PocketBase exited before becoming healthy (exit {_process.ExitCode}).\n{GetLogs()}"
                );
            }

            try
            {
                using var response = await _healthClient
                    .GetAsync($"{_baseUrl}/api/health")
                    .ConfigureAwait(false);
                if (response.StatusCode == HttpStatusCode.OK)
                    return;
            }
            catch (Exception exception)
                when (exception is HttpRequestException or TaskCanceledException)
            {
                lastError = exception;
            }

            await Task.Delay(100).ConfigureAwait(false);
        }

        throw new TimeoutException(
            $"PocketBase did not become healthy within {timeout.TotalSeconds:N0}s: {lastError?.Message}\n{GetLogs()}"
        );
    }

    private async Task CreateSchemaAsync()
    {
        var client = await CreateClientAsync().ConfigureAwait(false);

        await client
            .Settings.UpdateAsync(new { batch = new { enabled = true } })
            .ConfigureAwait(false);

        var schemas = PocketBaseSchemaBuilder.DiscoverModels(typeof(PocketBaseModel).Assembly);
        var migrator = new PocketBaseSchemaMigrator(client);
        await migrator.MigrateAsync(schemas).ConfigureAwait(false);

        await client
            .Collection("users")
            .CreateAsync(
                new
                {
                    email = UserEmail,
                    password = UserPassword,
                    passwordConfirm = UserPassword,
                    name = "Test User",
                }
            )
            .ConfigureAwait(false);
    }

    private void CleanupProcess()
    {
        var process = _process;
        _process = null;

        if (process is null)
            return;

        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                if (!process.WaitForExit(5000))
                    process.WaitForExit();
            }
        }
        catch (InvalidOperationException)
        {
            // Already exited.
        }
        finally
        {
            process.Dispose();
        }
    }

    private void DeleteTestRoot()
    {
        var directory = _testRoot;
        _testRoot = null;

        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
            return;

        for (var attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                Directory.Delete(directory, recursive: true);
                return;
            }
            catch (IOException) when (attempt < 9)
            {
                Thread.Sleep(100);
            }
            catch (UnauthorizedAccessException) when (attempt < 9)
            {
                Thread.Sleep(100);
            }
            catch (IOException)
            {
                return;
            }
            catch (UnauthorizedAccessException)
            {
                return;
            }
        }
    }

    private void AppendLog(string stream, string? line)
    {
        if (line is null)
            return;

        lock (_logsGate)
            _logs.Add($"[{stream}] {line}");
    }

    private string GetLogs()
    {
        lock (_logsGate)
            return _logs.Count == 0 ? "(no server output captured)" : string.Join('\n', _logs);
    }

    private static string FindPocketBaseExecutable()
    {
        var candidates = new[] { AppContext.BaseDirectory, Environment.CurrentDirectory };

        foreach (var start in candidates)
        {
            var directory = new DirectoryInfo(start);
            while (directory is not null)
            {
                var executable = Path.Combine(
                    directory.FullName,
                    "pocketbase",
                    OperatingSystem.IsWindows() ? "pocketbase.exe" : "pocketbase"
                );

                if (File.Exists(executable))
                    return executable;

                directory = directory.Parent;
            }
        }

        throw new FileNotFoundException(
            "Could not locate the PocketBase executable. Expected 'pocketbase/pocketbase.exe' "
                + "in the repository root."
        );
    }

    private static int GetFreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
