using Alder.Avalonia.Controls;
using Docket.ViewModels.Modals;

namespace Docket.Framework;

/// <summary>
///     Shows Alder modals with typed view models and typed results.
/// </summary>
public interface IModalService
{
    Task<ModalResult<TResult>> ShowAsync<TModal, TResult>(
        DialogOptions? options = null,
        CancellationToken cancellationToken = default
    )
        where TModal : ModalViewModel<TResult>;

    Task<ModalResult<TResult>> ShowAsync<TModal, TResult, TParameter>(
        TParameter parameter,
        DialogOptions? options = null,
        CancellationToken cancellationToken = default
    )
        where TModal : ModalViewModel<TResult>, IModalParameter<TParameter>
        where TParameter : notnull;

    Task ShowAsync<TModal>(
        DialogOptions? options = null,
        CancellationToken cancellationToken = default
    )
        where TModal : ModalViewModel;

    Task<bool> CloseAsync<TResult>(ModalViewModel<TResult> modal, TResult result);

    Task<bool> CloseAsync(ModalViewModel modal);

    Task<bool> DismissAsync(ModalViewModel modal);
}
