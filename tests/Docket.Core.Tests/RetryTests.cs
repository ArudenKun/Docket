using Docket.Core.Resilience;

namespace Docket.Core.Tests;

public class RetryTests
{
    private static RetryOptions FastOptions(int maxAttempts = 3) =>
        new()
        {
            MaxAttempts = maxAttempts,
            BaseDelay = TimeSpan.FromMilliseconds(1),
            MaxDelay = TimeSpan.FromMilliseconds(2),
        };

    [Fact]
    public void Execute_retries_until_success()
    {
        var attempts = 0;
        var value = Retry.Execute(
            () =>
            {
                attempts++;
                if (attempts < 3)
                    throw new InvalidOperationException("not yet");
                return 42;
            },
            FastOptions()
        );

        Assert.Equal(42, value);
        Assert.Equal(3, attempts);
    }

    [Fact]
    public void Execute_wraps_exhausted_attempts()
    {
        var attempts = 0;
        var error = Assert.Throws<MaxRetriesException>(() =>
            Retry.Execute(
                () =>
                {
                    attempts++;
                    throw new InvalidOperationException($"failure {attempts}");
                },
                FastOptions(2)
            )
        );

        Assert.Equal(2, error.Attempts);
        Assert.Equal(["failure 1", "failure 2"], error.Exceptions.Select(x => x.Message));
        Assert.IsType<InvalidOperationException>(error.InnerException);
        Assert.Equal("failure 2", error.InnerException!.Message);
    }

    [Fact]
    public void Rejected_or_blocked_retries_stop_with_expected_exception()
    {
        var attempts = 0;
        var original = new ArgumentException("do not retry");
        var thrown = Assert.Throws<ArgumentException>(() =>
            Retry.Execute(
                () =>
                {
                    attempts++;
                    throw original;
                },
                FastOptions() with
                {
                    ShouldRetry = ex => ex is not ArgumentException,
                }
            )
        );
        Assert.Same(original, thrown);
        Assert.Equal(1, attempts);

        attempts = 0;
        var blocked = Assert.Throws<RetryBlockedException>(() =>
            Retry.Execute(
                () =>
                {
                    attempts++;
                    throw new InvalidOperationException("blocked");
                },
                FastOptions() with
                {
                    OnRetry = _ => false,
                }
            )
        );
        Assert.Equal(1, blocked.Attempts);
        Assert.Equal(1, attempts);
    }

    [Fact]
    public async Task Async_execute_retries_and_honors_cancellation()
    {
        var attempts = 0;
        var value = await Retry.ExecuteAsync(
            async () =>
            {
                attempts++;
                await Task.Yield();
                if (attempts < 2)
                    throw new InvalidOperationException("retry");
                return 7;
            },
            FastOptions()
        );
        Assert.Equal(7, value);
        Assert.Equal(2, attempts);

        using var cts = new CancellationTokenSource();
        attempts = 0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await Retry.ExecuteAsync(
                async () =>
                {
                    attempts++;
                    await Task.Yield();
                    throw new InvalidOperationException("retry");
                },
                FastOptions() with
                {
                    OnRetry = _ =>
                    {
                        cts.Cancel();
                        return true;
                    },
                },
                cts.Token
            )
        );
        Assert.Equal(1, attempts);

        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(async () =>
            await Retry.ExecuteAsync(
                () =>
                {
                    attempts++;
                    return Task.CompletedTask;
                },
                FastOptions(),
                cancelled.Token
            )
        );
    }
}
