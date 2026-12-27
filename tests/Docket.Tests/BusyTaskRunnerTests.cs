using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Docket.Controls;
using Docket.Tasks;
using Docket.ViewModels;

namespace Docket.Tests;

public sealed class BusyTaskRunnerTests
{
    [AvaloniaFact]
    public async Task Run_tracks_busy_state_and_text()
    {
        var runner = new LocalTaskRunner();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var changes = new List<(bool IsBusy, string BusyText)>();

        runner.PropertyChanged += (_, e) =>
        {
            if (
                e.PropertyName is nameof(BusyTaskRunner.IsBusy)
                    or nameof(BusyTaskRunner.BusyText)
            )
            {
                changes.Add((runner.IsBusy, runner.BusyText));
            }
        };

        var operation = runner.TryRunBusyAsync(
            async _ =>
            {
                await release.Task;
                return 42;
            },
            "Working"
        );

        Assert.True(runner.IsBusy);
        Assert.Equal("Working", runner.BusyText);
        Assert.False(operation.IsCompleted);

        release.TrySetResult();
        var result = await operation;

        Assert.True(result.Success);
        Assert.Equal(42, result.Value);
        Assert.False(runner.IsBusy);
        Assert.Equal(string.Empty, runner.BusyText);
        Assert.Contains(changes, change => change.IsBusy && change.BusyText == "Working");
        Assert.Contains(changes, change => !change.IsBusy && change.BusyText == string.Empty);
    }

    [AvaloniaFact]
    public async Task CancelPrevious_cancels_the_previous_operation_and_replaces_busy_text()
    {
        var runner = new LocalTaskRunner();
        var firstStarted = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var firstCanceled = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var secondRelease = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously
        );

        var first = runner.TryRunBusyAsync(
            async ct =>
            {
                ct.Register(() => firstCanceled.TrySetResult());
                firstStarted.TrySetResult();
                await Task.Delay(Timeout.Infinite, ct);
                return 1;
            },
            "First"
        );

        await firstStarted.Task;

        var second = runner.TryRunBusyAsync(
            async _ =>
            {
                await secondRelease.Task;
                return 2;
            },
            "Second"
        );

        var firstResult = await first;

        Assert.False(firstResult.Success);
        Assert.Equal(default, firstResult.Value);
        Assert.True(firstCanceled.Task.IsCompleted);
        Assert.True(runner.IsBusy);
        Assert.Equal("Second", runner.BusyText);

        secondRelease.TrySetResult();
        var secondResult = await second;

        Assert.True(secondResult.Success);
        Assert.Equal(2, secondResult.Value);
        Assert.False(runner.IsBusy);
        Assert.Equal(string.Empty, runner.BusyText);
    }

    [AvaloniaFact]
    public async Task IgnoreIfBusy_returns_false_while_an_operation_is_active()
    {
        var runner = new LocalTaskRunner();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var first = runner.TryRunBusyAsync(
            async _ =>
            {
                await release.Task;
                return 1;
            },
            "First"
        );

        var ignored = await runner.TryRunBusyAsync(
            _ => Task.FromResult(2),
            "Ignored",
            BusyMode.IgnoreIfBusy
        );

        Assert.False(ignored.Success);
        Assert.Equal(default, ignored.Value);
        Assert.Equal("First", runner.BusyText);

        release.TrySetResult();
        var firstResult = await first;

        Assert.True(firstResult.Success);
        Assert.Equal(1, firstResult.Value);
        Assert.False(runner.IsBusy);
        Assert.Equal(string.Empty, runner.BusyText);
    }

    [AvaloniaFact]
    public async Task Concurrent_operations_keep_busy_until_all_finish()
    {
        var runner = new LocalTaskRunner();
        var firstRelease = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var secondRelease = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously
        );

        var first = runner.TryRunBusyAsync(
            async _ =>
            {
                await firstRelease.Task;
                return 1;
            },
            "First",
            BusyMode.Concurrent
        );

        var second = runner.TryRunBusyAsync(
            async _ =>
            {
                await secondRelease.Task;
                return 2;
            },
            "Second",
            BusyMode.Concurrent
        );

        Assert.True(runner.IsBusy);
        Assert.Equal("Second", runner.BusyText);

        firstRelease.TrySetResult();
        var firstResult = await first;

        Assert.True(firstResult.Success);
        Assert.True(runner.IsBusy);

        secondRelease.TrySetResult();
        var secondResult = await second;

        Assert.True(secondResult.Success);
        Assert.False(runner.IsBusy);
        Assert.Equal(string.Empty, runner.BusyText);
    }

    [AvaloniaFact]
    public async Task CancelBusy_clears_state_and_cancels_active_operations()
    {
        var runner = new LocalTaskRunner();
        var canceled = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously
        );

        var operation = runner.TryRunBusyAsync(
            async ct =>
            {
                ct.Register(() => canceled.TrySetResult());
                await Task.Delay(Timeout.Infinite, ct);
                return 1;
            },
            "Working"
        );

        Assert.True(runner.IsBusy);
        Assert.Equal("Working", runner.BusyText);

        runner.CancelBusy();

        Assert.False(runner.IsBusy);
        Assert.Equal(string.Empty, runner.BusyText);
        Assert.True(canceled.Task.IsCompleted);

        var result = await operation;
        Assert.False(result.Success);
        Assert.False(runner.IsBusy);
        Assert.Equal(string.Empty, runner.BusyText);
    }

    [AvaloniaFact]
    public async Task ViewModel_busy_helper_logs_exceptions_and_resets_busy_state()
    {
        var logs = new TestLogCollector();
        var (manager, _) = RegionManagerFactory.Create();
        using var services = new TestServices(manager, logs);
        var viewModel = new TestViewModel { LazyServiceProvider = services.LazyServiceProvider };

        var result = await viewModel.TryBusyAsync<int>(
            _ => throw new InvalidOperationException("boom"),
            "Failing",
            showException: false
        );

        Assert.False(result.Success);
        Assert.Equal(default, result.Value);
        Assert.False(viewModel.LocalTaskRunner.IsBusy);
        Assert.Equal(string.Empty, viewModel.LocalTaskRunner.BusyText);
        Assert.True(logs.Contains("boom"));
    }

    [AvaloniaFact]
    public async Task BusyArea_tracks_the_bound_task_runner()
    {
        var runner = new LocalTaskRunner();
        var area = new BusyArea { TaskRunner = runner };
        var window = new Window { Content = area };
        window.Show();

        try
        {
            var release = new TaskCompletionSource(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            var operation = runner.TryRunBusyAsync(
                async _ =>
                {
                    await release.Task;
                    return 1;
                },
                "Loading"
            );

            Assert.True(area.IsBusy);
            Assert.Equal("Loading", area.BusyText);

            release.TrySetResult();
            await operation;

            Assert.False(area.IsBusy);
            Assert.Equal(string.Empty, area.BusyText);
        }
        finally
        {
            window.Close();
        }
    }
}
