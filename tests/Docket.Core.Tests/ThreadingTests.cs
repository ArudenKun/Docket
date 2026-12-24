using Docket.Core.Threading;
using Microsoft.Extensions.Time.Testing;

namespace Docket.Core.Tests;

public class ThreadingTests
{
    [Fact]
    public void Debouncer_replaces_pending_action_and_runs_last_after_delay()
    {
        var clock = new FakeTimeProvider();
        using var debouncer = new Debouncer(
            TimeSpan.FromSeconds(1),
            clock,
            captureContext: false
        );
        var calls = new List<int>();

        debouncer.Invoke(() => calls.Add(1));
        clock.Advance(TimeSpan.FromMilliseconds(600));
        debouncer.Invoke(() => calls.Add(2));
        clock.Advance(TimeSpan.FromMilliseconds(999));

        Assert.Empty(calls);
        Assert.True(debouncer.IsPending);

        clock.Advance(TimeSpan.FromMilliseconds(1));

        Assert.Equal([2], calls);
        Assert.False(debouncer.IsPending);
    }

    [Fact]
    public async Task Debouncer_cancels_running_action_when_replaced_or_disposed()
    {
        var clock = new FakeTimeProvider();
        using var debouncer = new Debouncer(
            TimeSpan.FromSeconds(1),
            clock,
            captureContext: false
        );
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstCancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        debouncer.Invoke(async ct =>
        {
            firstStarted.SetResult();
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            }
            catch (OperationCanceledException)
            {
                firstCancelled.SetResult();
                throw;
            }
        });
        clock.Advance(TimeSpan.FromSeconds(1));
        await firstStarted.Task;

        debouncer.Invoke(() => { });
        await firstCancelled.Task.WaitAsync(TimeSpan.FromSeconds(2));

        debouncer.Flush();
        Assert.False(debouncer.IsPending);
    }

    [Fact]
    public void Debouncer_flush_cancel_and_error_event()
    {
        var clock = new FakeTimeProvider();
        using var debouncer = new Debouncer(
            TimeSpan.FromSeconds(1),
            clock,
            captureContext: false
        );

        Exception? reported = null;
        debouncer.Error += (_, exception) => reported = exception;
        debouncer.Invoke(() => throw new InvalidOperationException("boom"));
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal("boom", reported?.Message);

        var calls = 0;
        debouncer.Invoke(() => calls++);
        debouncer.Cancel();
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(0, calls);

        debouncer.Invoke(() => calls++);
        debouncer.Flush();
        Assert.Equal(1, calls);
        Assert.False(debouncer.IsPending);
    }

    [Fact]
    public void Throttler_runs_leading_and_trailing_calls()
    {
        var clock = new FakeTimeProvider();
        using var throttler = new Throttler(
            TimeSpan.FromSeconds(1),
            leading: true,
            trailing: true,
            clock,
            captureContext: false
        );
        var calls = new List<string>();

        throttler.Invoke(() => calls.Add("first"));
        throttler.Invoke(() => calls.Add("second"));
        throttler.Invoke(() => calls.Add("third"));

        Assert.Equal(["first"], calls);

        clock.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal(["first", "third"], calls);
    }

    [Fact]
    public void Throttler_supports_trailing_only_and_dropping_trailing_calls()
    {
        var clock = new FakeTimeProvider();
        using var trailingOnly = new Throttler(
            TimeSpan.FromSeconds(1),
            leading: false,
            trailing: true,
            clock,
            captureContext: false
        );
        var calls = 0;
        trailingOnly.Invoke(() => calls++);
        trailingOnly.Invoke(() => calls += 10);
        Assert.Equal(0, calls);
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(10, calls);

        using var leadingOnly = new Throttler(
            TimeSpan.FromSeconds(1),
            leading: true,
            trailing: false,
            clock,
            captureContext: false
        );
        calls = 0;
        leadingOnly.Invoke(() => calls++);
        leadingOnly.Invoke(() => calls += 10);
        Assert.Equal(1, calls);
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(1, calls);
    }

    [Fact]
    public void Throttler_cancel_and_error_event()
    {
        var clock = new FakeTimeProvider();
        using var throttler = new Throttler(
            TimeSpan.FromSeconds(1),
            leading: false,
            trailing: true,
            clock,
            captureContext: false
        );
        Exception? reported = null;
        throttler.Error += (_, exception) => reported = exception;

        throttler.Invoke(() => throw new InvalidOperationException("boom"));
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal("boom", reported?.Message);

        var calls = 0;
        throttler.Invoke(() => calls++);
        throttler.Cancel();
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(0, calls);
    }

    [Fact]
    public void Guard_is_atomic_claim_release_flag()
    {
        var guard = new Guard();
        Assert.False(guard.IsClaimed);
        Assert.True(guard.TryClaim);
        Assert.True(guard.IsClaimed);
        Assert.False(guard.TryClaim);
        guard.Release();
        Assert.False(guard.IsClaimed);
        guard.Claim();
        Assert.True(guard == true);
        Assert.False(false == guard);
        guard.Release();
        Assert.True(guard == false);
    }

    [Fact]
    public void Atomic_operations_swap_and_clamp()
    {
        var value = 1;
        Assert.False(AtomicOperations.CompareAndSwap(ref value, 2, 0));
        Assert.Equal(1, value);
        Assert.True(AtomicOperations.CompareAndSwap(ref value, 2, 1, out var original));
        Assert.Equal(1, original);
        Assert.Equal(2, value);

        var counter = 1;
        Assert.Equal(1, AtomicOperations.Increment(ref counter, 2));
        Assert.Equal(2, counter);
        Assert.Equal(2, AtomicOperations.Increment(ref counter, 2));
        Assert.Equal(2, counter);

        var down = 1;
        Assert.Equal(1, AtomicOperations.Decrement(ref down, 1));
        Assert.Equal(1, down);
        Assert.Equal(1, AtomicOperations.Decrement(ref down, 1));
    }
}
