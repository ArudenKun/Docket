using Alder.Avalonia.Controls;
using AsyncNavigation.Abstractions;
using Avalonia.Controls;
using Docket.ViewModels.Modals;
using Microsoft.Extensions.DependencyInjection;
using Volo.Abp.DependencyInjection;

namespace Docket.Framework;

public sealed class ModalService : IModalService, ISingletonDependency
{
    private readonly IServiceProvider _serviceProvider;
    private readonly IModalPresenter _presenter;
    private readonly Dictionary<ModalViewModel, OpenModal> _openModals = new();
    private readonly Lock _sync = new();

    public ModalService(IServiceProvider serviceProvider, IModalPresenter presenter)
    {
        _serviceProvider = serviceProvider;
        _presenter = presenter;
    }

    public Task<ModalResult<TResult>> ShowAsync<TDialog, TResult>(
        DialogOptions? options = null,
        CancellationToken cancellationToken = default
    )
        where TDialog : ModalViewModel<TResult> => ShowTypedAsync<TDialog, TResult>(null, options, cancellationToken);

    public Task<ModalResult<TResult>> ShowAsync<TDialog, TResult, TParameter>(
        TParameter parameter,
        DialogOptions? options = null,
        CancellationToken cancellationToken = default
    )
        where TDialog : ModalViewModel<TResult>, IModalParameter<TParameter>
        where TParameter : notnull
    {
        ArgumentNullException.ThrowIfNull(parameter);
        return ShowTypedAsync<TDialog, TResult>(
            async (dialog, token) =>
                await dialog.OnModalOpenedAsync(
                    parameter,
                    token
                ),
            options,
            cancellationToken
        );
    }

    public async Task ShowAsync<TDialog>(
        DialogOptions? options = null,
        CancellationToken cancellationToken = default
    )
        where TDialog : ModalViewModel =>
        await ShowSessionAsync<TDialog>(null, options, cancellationToken);

    public Task<bool> CloseAsync<TResult>(ModalViewModel<TResult> dialog, TResult result)
    {
        ArgumentNullException.ThrowIfNull(dialog);
        return CompleteAsync(dialog, completed: true, result);
    }

    public Task<bool> CloseAsync(ModalViewModel dialog)
    {
        ArgumentNullException.ThrowIfNull(dialog);
        return CompleteAsync(dialog, completed: true, null);
    }

    public Task<bool> DismissAsync(ModalViewModel dialog)
    {
        ArgumentNullException.ThrowIfNull(dialog);
        return CompleteAsync(dialog, completed: false, null);
    }

    private async Task<ModalResult<TResult>> ShowTypedAsync<TDialog, TResult>(
        Func<TDialog, CancellationToken, Task>? initialize,
        DialogOptions? options,
        CancellationToken cancellationToken
    )
        where TDialog : ModalViewModel<TResult>
    {
        var outcome = await ShowSessionAsync(initialize, options, cancellationToken);

        if (outcome.IsCompleted && outcome.Value is TResult value)
            return ModalResult<TResult>.Completed(value);

        return ModalResult<TResult>.Dismissed;
    }

    private async Task<ModalOutcome> ShowSessionAsync<TDialog>(
        Func<TDialog, CancellationToken, Task>? initialize,
        DialogOptions? options,
        CancellationToken cancellationToken
    )
        where TDialog : ModalViewModel
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (
            !ModalViewRegistry.TryGetViewId(typeof(TDialog), out var viewId)
        )
        {
            throw new InvalidOperationException(
                $"No modal view is registered for dialog view model '{typeof(TDialog).FullName}'."
            );
        }

        var scope = _serviceProvider.CreateAsyncScope();
        OpenModal? session = null;

        try
        {
            var view = scope.ServiceProvider.GetRequiredKeyedService<IView>(viewId.Value);
            if (view is not Control control)
            {
                throw new InvalidOperationException(
                    $"Modal view '{viewId.Value}' ({view.GetType().FullName}) must inherit from {nameof(Control)}."
                );
            }

            if (view.DataContext is not TDialog dialog)
            {
                throw new InvalidOperationException(
                    $"Modal view '{viewId.Value}' must have a DataContext of type '{typeof(TDialog).FullName}'."
                );
            }

            dialog.ModalService = this;
            session = new OpenModal(control, dialog);
            lock (_sync)
                _openModals[dialog] = session;

            if (initialize is not null)
            {
                await initialize(dialog, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
            }

            if (!session.IsClosed)
            {
                var showTask = _presenter.ShowAsync(control, options ?? CreateDefaultOptions());
                session.IsStarted = true;
                if (session.IsCloseRequested)
                    ClosePresenter(session);

                using var registration = cancellationToken.Register(() => Cancel(session));
                await showTask;
            }

            session.TryComplete(completed: false, value: null);
            if (session.CancelledByToken)
                throw new OperationCanceledException(cancellationToken);

            return session.Outcome;
        }
        finally
        {
            if (session is not null)
            {
                lock (_sync)
                    _openModals.Remove(session.Dialog);
                session.Dialog.ModalService = null;
            }

            await scope.DisposeAsync();
        }
    }

    private Task<bool> CompleteAsync(
        ModalViewModel dialog,
        bool completed,
        object? value
    )
    {
        OpenModal? session;
        lock (_sync)
            _openModals.TryGetValue(dialog, out session);

        if (session is null || !session.TryComplete(completed, value))
            return Task.FromResult(false);

        RequestClose(session);
        return Task.FromResult(true);
    }

    private void Cancel(OpenModal session)
    {
        if (session.TryComplete(completed: false, value: null, cancelled: true))
            RequestClose(session);
    }

    private void RequestClose(OpenModal session)
    {
        if (!session.TryBeginClose())
            return;

        if (session.IsStarted)
            ClosePresenter(session);
    }

    private void ClosePresenter(OpenModal session)
    {
        if (session.TryBeginPresenterClose())
            _presenter.Close(session.View);
    }

    private static DialogOptions CreateDefaultOptions() =>
        new()
        {
            Backdrop = DialogBackdrop.Blur,
            Buttons = DialogButtons.None,
            ShowCloseButton = true,
            CanEscapeDismiss = true,
            CanLightDismiss = true,
        };

    private readonly record struct ModalOutcome(bool IsCompleted, object? Value);

    private sealed class OpenModal(Control view, ModalViewModel dialog)
    {
        private readonly Lock _gate = new();
        private bool _closed;
        private bool _closeRequested;
        private bool _presenterCloseRequested;
        private bool _started;
        private bool _cancelledByToken;
        private ModalOutcome? _outcome;

        public Control View { get; } = view;

        public ModalViewModel Dialog { get; } = dialog;

        public bool IsClosed
        {
            get
            {
                lock (_gate)
                    return _closed;
            }
        }

        public bool IsCloseRequested
        {
            get
            {
                lock (_gate)
                    return _closeRequested;
            }
        }

        public bool CancelledByToken
        {
            get
            {
                lock (_gate)
                    return _cancelledByToken;
            }
        }

        public ModalOutcome Outcome
        {
            get
            {
                lock (_gate)
                    return _outcome ?? new ModalOutcome(false, null);
            }
        }

        public bool IsStarted
        {
            get
            {
                lock (_gate)
                    return _started;
            }
            set
            {
                lock (_gate)
                    _started = value;
            }
        }

        public bool TryComplete(bool completed, object? value, bool cancelled = false)
        {
            lock (_gate)
            {
                if (_closed)
                    return false;

                _closed = true;
                _cancelledByToken = cancelled;
                _outcome = new ModalOutcome(completed, value);
                return true;
            }
        }

        public bool TryBeginClose()
        {
            lock (_gate)
            {
                if (_closeRequested)
                    return false;

                _closeRequested = true;
                return true;
            }
        }

        public bool TryBeginPresenterClose()
        {
            lock (_gate)
            {
                if (_presenterCloseRequested)
                    return false;

                _presenterCloseRequested = true;
                return true;
            }
        }
    }
}
