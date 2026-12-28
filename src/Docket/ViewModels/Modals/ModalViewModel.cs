using Docket.Framework;

namespace Docket.ViewModels.Modals;

public abstract class ModalViewModel : ViewModel
{
    internal IModalService? ModalService { get; set; }

    protected Task<bool> CloseAsync() =>
        ModalService?.CloseAsync(this) ?? Task.FromResult(false);

    protected Task<bool> DismissAsync() =>
        ModalService?.DismissAsync(this) ?? Task.FromResult(false);
}

public abstract class ModalViewModel<TResult> : ModalViewModel
{
    protected Task<bool> CloseAsync(TResult result) =>
        ModalService?.CloseAsync(this, result) ?? Task.FromResult(false);
}

public interface IModalParameter<in TParameter>
{
    Task OnModalOpenedAsync(TParameter parameter, CancellationToken cancellationToken);
}
