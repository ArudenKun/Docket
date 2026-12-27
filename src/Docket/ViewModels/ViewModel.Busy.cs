using System.Runtime.CompilerServices;
using AsyncAwaitBestPractices;
using Docket.Tasks;
using Microsoft.Extensions.Logging;

namespace Docket.ViewModels;

public abstract partial class ViewModel
{
    protected virtual void SetBusy(
        Func<Task> func,
        string busyText = "",
        BusyMode mode = BusyMode.CancelPrevious,
        bool showException = true,
                bool shouldCatch = true,
        CancellationToken cancellationToken = default,
        [CallerMemberName] string? caller = null
    ) => SetBusy(_ => func(), busyText, mode, showException, shouldCatch, cancellationToken, caller);

    protected virtual void SetBusy(
        Func<CancellationToken, Task> func,
        string busyText = "",
        BusyMode mode = BusyMode.CancelPrevious,
        bool showException = true,
                bool shouldCatch = true,
        CancellationToken cancellationToken = default,
        [CallerMemberName] string? caller = null
    ) =>
        SetBusyAsync(func, busyText, mode, showException, shouldCatch, cancellationToken)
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
                bool shouldCatch = true,
        CancellationToken cancellationToken = default
    ) => SetBusyAsync(_ => func(), busyText, mode, showException, shouldCatch, cancellationToken);

    protected virtual async Task SetBusyAsync(
        Func<CancellationToken, Task> func,
        string busyText = "",
        BusyMode mode = BusyMode.CancelPrevious,
        bool showException = true,
                bool shouldCatch = true,
        CancellationToken cancellationToken = default
    ) =>
        await TrySetBusyAsync<object?>(
            async ct =>
            {
                await func(ct);
                return null;
            },
            busyText,
            mode,
            showException,
            shouldCatch,
            cancellationToken
        );


    protected virtual Task<(bool Success, TResult? Value)> TrySetBusyAsync<TResult>(
        Func<Task<TResult>> func,
        string busyText = "",
        BusyMode mode = BusyMode.CancelPrevious,
        bool showException = true,
                bool shouldCatch = true,
        CancellationToken cancellationToken = default
    ) => TrySetBusyAsync(_ => func(), busyText, mode, showException, shouldCatch, cancellationToken);

    protected virtual async Task<(bool Success, TResult? Value)> TrySetBusyAsync<TResult>(
        Func<CancellationToken, Task<TResult>> func,
        string busyText = "",
        BusyMode mode = BusyMode.CancelPrevious,
        bool showException = true,
        bool shouldCatch = true,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            return await LocalTaskRunner.TryRunBusyAsync(
                func,
                busyText,
                mode,
                cancellationToken
            );
        }
        catch (Exception ex)
        {
            if (!LogException(ex, shouldCatch: shouldCatch, shouldDisplay: showException))
            {
                throw;
            }

            return (false, default);
        }
    }

    protected virtual void CancelBusy() => LocalTaskRunner.CancelBusy();
}
