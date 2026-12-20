using System.Runtime.CompilerServices;
using AsyncAwaitBestPractices;
using Microsoft.Extensions.Logging;
using ReactiveUI.Primitives.Disposables;
using ReactiveUI.SourceGenerators;

namespace Docket.ViewModels;

public enum BusyMode
{
    /// <summary>Cancels any in-flight busy operation and replaces it (e.g., search/filter).</summary>
    CancelPrevious,

    /// <summary>Ignores the call if another busy operation is already running (e.g., double-click protection).</summary>
    IgnoreIfBusy,

    /// <summary>Runs operations in parallel and keeps IsBusy true until all finish.</summary>
    Concurrent,
}

public abstract partial class ViewModel
{
    private sealed class BusyGeneration : IDisposable
    {
        private readonly CancellationTokenSource _cts = new();
        private readonly LeasedDisposable _lifetime;

        public BusyGeneration()
        {
            _lifetime = new LeasedDisposable(_cts);
        }

        public CancellationToken Token => _cts.Token;

        public IDisposable Lease() => _lifetime.Lease();

        public void Cancel()
        {
            try
            {
                _cts.Cancel();
            }
            catch (ObjectDisposedException) { }
        }

        public void Dispose() => _lifetime.Dispose();
    }

    private readonly Lock _busyLock = new();
    private BusyGeneration? _currentGeneration;
    private int _activeOperations;

    [Reactive]
    public partial bool IsBusy { get; set; }

    [Reactive]
    public partial string BusyText { get; set; } = string.Empty;

    protected virtual void SetBusy(
        Func<Task> func,
        string busyText = "",
        BusyMode mode = BusyMode.CancelPrevious,
        bool showException = true,
        CancellationToken cancellationToken = default,
        [CallerMemberName] string? caller = null
    ) => SetBusy(_ => func(), busyText, mode, showException, cancellationToken, caller);

    protected virtual void SetBusy(
        Func<CancellationToken, Task> func,
        string busyText = "",
        BusyMode mode = BusyMode.CancelPrevious,
        bool showException = true,
        CancellationToken cancellationToken = default,
        [CallerMemberName] string? caller = null
    ) =>
        SetBusyAsync(func, busyText, mode, showException, cancellationToken)
            .SafeFireAndForget(ex =>
                Logger.LogError(
                    ex,
                    "An unhandled error occurred in {Type}:{Caller}",
                    GetType().FullName,
                    caller
                )
            );

    protected virtual Task SetBusyAsync(
        Func<Task> func,
        string busyText = "",
        BusyMode mode = BusyMode.CancelPrevious,
        bool showException = true,
        CancellationToken cancellationToken = default
    ) => SetBusyAsync(_ => func(), busyText, mode, showException, cancellationToken);

    protected virtual async Task SetBusyAsync(
        Func<CancellationToken, Task> func,
        string busyText = "",
        BusyMode mode = BusyMode.CancelPrevious,
        bool showException = true,
        CancellationToken cancellationToken = default
    )
    {
        await TrySetBusyAsync<object?>(
            async ct =>
            {
                await func(ct);
                return null;
            },
            busyText,
            mode,
            showException,
            cancellationToken
        );
    }

    protected virtual Task<(bool Success, TResult? Value)> TrySetBusyAsync<TResult>(
        Func<Task<TResult>> func,
        string busyText = "",
        BusyMode mode = BusyMode.CancelPrevious,
        bool showException = true,
        CancellationToken cancellationToken = default
    ) => TrySetBusyAsync(_ => func(), busyText, mode, showException, cancellationToken);

    protected virtual async Task<(bool Success, TResult? Value)> TrySetBusyAsync<TResult>(
        Func<CancellationToken, Task<TResult>> func,
        string busyText = "",
        BusyMode mode = BusyMode.CancelPrevious,
        bool showException = true,
        CancellationToken cancellationToken = default
    )
    {
        BusyGeneration generation;
        BusyGeneration? generationToCancel = null;
        IDisposable lease;

        lock (_busyLock)
        {
            if (mode == BusyMode.IgnoreIfBusy && _activeOperations > 0)
            {
                return (false, default);
            }

            if (mode == BusyMode.CancelPrevious)
            {
                generationToCancel = _currentGeneration;
                _currentGeneration = null;
                _activeOperations = 0;
            }

            _currentGeneration ??= new BusyGeneration();
            generation = _currentGeneration;
            lease = generation.Lease();
            _activeOperations++;
        }

        CancelGeneration(generationToCancel);

        using (lease)
        using (
            var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(
                generation.Token,
                cancellationToken
            )
        )
        {
            SetBusyState(isBusy: true, busyText);

            try
            {
                linkedCts.Token.ThrowIfCancellationRequested();
                var result = await func(linkedCts.Token);
                return (true, result);
            }
            catch (OperationCanceledException) when (linkedCts.IsCancellationRequested)
            {
                return (false, default);
            }
            catch (Exception ex)
            {
                if (!LogException(ex, shouldCatch: true, shouldDisplay: showException))
                {
                    throw;
                }

                return (false, default);
            }
            finally
            {
                bool shouldReset;
                BusyGeneration? generationToDispose = null;

                lock (_busyLock)
                {
                    if (ReferenceEquals(_currentGeneration, generation))
                    {
                        _activeOperations--;
                        shouldReset = _activeOperations == 0;
                        if (shouldReset)
                        {
                            _currentGeneration = null;
                            generationToDispose = generation;
                        }
                    }
                    else
                    {
                        shouldReset = false;
                    }
                }

                generationToDispose?.Dispose();

                if (shouldReset)
                {
                    ResetBusyState();
                }
            }
        }
    }

    protected virtual void CancelBusy()
    {
        BusyGeneration? generationToCancel;

        lock (_busyLock)
        {
            generationToCancel = _currentGeneration;
            _currentGeneration = null;
            _activeOperations = 0;
        }

        ResetBusyState();
        CancelGeneration(generationToCancel);
    }

    private static void CancelGeneration(BusyGeneration? generation)
    {
        if (generation is null)
            return;

        generation.Cancel();
        generation.Dispose();
    }

    protected virtual void SetBusyState(bool isBusy, string busyText)
    {
        IsBusy = isBusy;
        BusyText = busyText;
    }

    protected virtual void ResetBusyState() => SetBusyState(isBusy: false, busyText: string.Empty);
}
