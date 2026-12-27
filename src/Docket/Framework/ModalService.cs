using System.Diagnostics.CodeAnalysis;
using Alder.Avalonia.Controls;
using AsyncNavigation;
using AsyncNavigation.Abstractions;
using AsyncNavigation.Core;
using Avalonia.Controls;
using Docket.Navigation.Regions;
using Docket.Views;
using Microsoft.Extensions.DependencyInjection;
using Volo.Abp.DependencyInjection;
using DialogResult = AsyncNavigation.Core.DialogResult;

namespace Docket.Framework;

// Drop : DialogService and both attributes if IDialogService should keep using window dialogs.
// If IDialogService should also open Alder modals, override ShowDialogAsync here as well.
[Dependency(ReplaceServices = true)]
[ExposeServices(typeof(IDialogService), IncludeSelf = true)]
public class ModalService : DialogService, ISingletonDependency
{
    private readonly IServiceProvider _serviceProvider;
    private readonly IPlatformService _platformService;

    public ModalService(IServiceProvider serviceProvider, IPlatformService platformService)
        : base(serviceProvider, platformService)
    {
        _serviceProvider = serviceProvider;
        _platformService = platformService;
    }

    public async Task<ModalResult<TResult>> ShowAsync<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.Interfaces)] TDialog,
        TResult,
        TParameter
    >(
        TParameter parameter,
        DialogOptions? dialogOptions = null,
        CancellationToken cancellationToken = default
    )
        where TDialog : IView
        where TParameter : notnull
        where TResult : notnull
    {
        var dialogParameters = new DialogParameters
        {
            { GetTypedParameterKey<TDialog>(), parameter },
        };

        var result = await ShowModalAsync<TDialog>(
            dialogParameters,
            dialogOptions,
            cancellationToken
        );

        if (result is { Status: DialogStatus.Cancelled or DialogStatus.Closed })
        {
            return ModalResult<TResult>.Dismissed;
        }

        if (
            result.Parameters is not null
            && result.Parameters.TryGetValue<TResult>(
                GetModalResultKey<TDialog>(),
                out var modalResult
            )
        )
        {
            return ModalResult<TResult>.Completed(modalResult);
        }

        return ModalResult<TResult>.Dismissed;
    }

    public Task<IDialogResult> ShowModalAsync<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.Interfaces)] TDialog
    >(
        IDialogParameters? parameters = null,
        DialogOptions? dialogOptions = null,
        CancellationToken cancellationToken = default
    )
        where TDialog : IView =>
        ShowModalAsync(typeof(TDialog).GetViewId(), parameters, dialogOptions, cancellationToken);

    public async Task<IDialogResult> ShowModalAsync(
        ViewId viewId,
        IDialogParameters? parameters = null,
        DialogOptions? dialogOptions = null,
        CancellationToken cancellationToken = default
    )
    {
        var (control, aware) = ResolveDialogView(viewId.Value);

        var opened = false;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            await aware.OnDialogOpenedAsync(parameters, cancellationToken);
            opened = true;
            cancellationToken.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException)
        {
            if (opened)
            {
                await NotifyClosedSafeAsync(aware, DialogResult.Cancelled);
            }

            return DialogResult.Cancelled;
        }

        return await ShowAlderModalAsync(control, aware, dialogOptions, cancellationToken);
    }

    private async Task<IDialogResult> ShowAlderModalAsync(
        Control view,
        IDialogAware dialogAware,
        DialogOptions? dialogOptions = null,
        CancellationToken cancellationToken = default
    )
    {
        if (cancellationToken.IsCancellationRequested)
        {
            await NotifyClosedSafeAsync(dialogAware, DialogResult.Cancelled);
            return DialogResult.Cancelled;
        }

        var closeState = new DialogCloseState();
        var sync = new object();
        var isClosing = false;
        var modalExited = false;

        dialogOptions ??= new DialogOptions
        {
            CanEscapeDismiss = false,
            CanLightDismiss = true,
            Backdrop = DialogBackdrop.Blur,
            Buttons = DialogButtons.None,
            ShowCloseButton = true,
        };

        void RequestModalClose()
        {
            _platformService.PostToUIThread(() =>
            {
                lock (sync)
                {
                    if (modalExited)
                    {
                        return;
                    }
                }

                Dialog.Close(view);
            });
        }

        async Task OnRequestClose(object? sender, DialogCloseEventArgs args)
        {
            lock (sync)
            {
                if (closeState.IsHandled || isClosing || modalExited)
                {
                    return;
                }

                isClosing = true;
            }

            try
            {
                await dialogAware.OnDialogClosingAsync(args.DialogResult, args.CancellationToken);
                args.CancellationToken.ThrowIfCancellationRequested();

                bool shouldClose;
                lock (sync)
                {
                    if (modalExited)
                    {
                        return;
                    }

                    shouldClose = closeState.TrySetResult(args.DialogResult);
                }

                if (shouldClose)
                {
                    RequestModalClose();
                }
            }
            catch (OperationCanceledException)
            {
                lock (sync)
                {
                    isClosing = false;
                }
            }
            catch (Exception)
            {
                lock (sync)
                {
                    isClosing = false;
                }

                throw;
            }
        }

        dialogAware.RequestCloseAsync += OnRequestClose;

        try
        {
            await using var cancellationRegistration = cancellationToken.Register(() =>
            {
                bool shouldClose;
                lock (sync)
                {
                    if (modalExited)
                    {
                        return;
                    }

                    shouldClose = closeState.TrySetCancelled();
                }

                if (shouldClose)
                {
                    RequestModalClose();
                }
            });

            await Dialog.ShowModalAsync(view, dialogOptions);
        }
        finally
        {
            lock (sync)
            {
                modalExited = true;
            }

            dialogAware.RequestCloseAsync -= OnRequestClose;
        }

        bool needsExternalCloseNotification;
        lock (sync)
        {
            needsExternalCloseNotification = !closeState.IsHandled && !isClosing;
            if (needsExternalCloseNotification)
            {
                isClosing = true;
            }
        }

        var externalResult = DialogResult.Cancelled; // Map Alder's return value here if it returns one
        if (needsExternalCloseNotification)
        {
            try
            {
                await dialogAware.OnDialogClosingAsync(externalResult, CancellationToken.None);
            }
            catch (OperationCanceledException)
            {
                // Already dismissed; hook a pre-close callback on DialogOptions to veto external closes.
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"OnDialogClosingAsync failed: {ex}");
            }
        }

        IDialogResult finalResult;
        lock (sync)
        {
            closeState.TrySetResult(externalResult);
            finalResult = closeState.GetResultOrDefault();
        }

        await NotifyClosedSafeAsync(dialogAware, finalResult);
        return finalResult;
    }

    private (Control View, IDialogAware Aware) ResolveDialogView(string name)
    {
        var view = _serviceProvider.GetRequiredKeyedService<IView>(name);
        if (view is not Control control)
        {
            throw new InvalidOperationException(
                $"Dialog view '{name}' ({view.GetType().FullName}) must inherit from {nameof(Control)} to be hosted in an Alder modal."
            );
        }

        if (view.DataContext is IDialogAware aware)
        {
            return (control, aware);
        }

        aware = ResolveDialogViewModel(name);
        view.DataContext = aware;

        return (control, aware);
    }

    private IDialogAware ResolveDialogViewModel(string name) =>
        _serviceProvider.GetRequiredKeyedService<IDialogAware>(name);

    private static async Task NotifyClosedSafeAsync(
        IDialogAware dialogAware,
        IDialogResult dialogResult
    )
    {
        try
        {
            await dialogAware.OnDialogClosedAsync(dialogResult, CancellationToken.None);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"OnDialogClosedAsync failed: {ex}");
        }
    }

    public static string GetTypedParameterKey<TDialog>()
        where TDialog : IView => $"{typeof(TDialog).GetViewId().Value}__Typed_Parameters";

    public static string GetModalResultKey<TDialog>()
        where TDialog : IView => $"{typeof(TDialog).GetViewId().Value}__ModalResult";

    private sealed class DialogCloseState
    {
        private IDialogResult? _result;

        public bool IsHandled => _result is not null;

        public bool TrySetResult(IDialogResult result)
        {
            if (_result is not null)
            {
                return false;
            }

            _result = result;
            return true;
        }

        public bool TrySetCancelled() => TrySetResult(DialogResult.Cancelled);

        public IDialogResult GetResultOrDefault() =>
            _result ?? new DialogResult(DialogButtonResult.None);
    }
}
