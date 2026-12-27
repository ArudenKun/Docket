using AsyncNavigation.Abstractions;
using AsyncNavigation.Core;

namespace Docket.ViewModels.Dialogs;

public abstract class DialogViewModel : NavigationViewModel, IDialogAware
{
    /// <inheritdoc/>
    public abstract string Title { get; }

    /// <inheritdoc/>
    public Task OnDialogOpenedAsync(
        IDialogParameters? parameters,
        CancellationToken cancellationToken
    ) => Task.CompletedTask;

    /// <inheritdoc/>
    public Task OnDialogClosingAsync(
        IDialogResult? dialogResult,
        CancellationToken cancellationToken
    ) => Task.CompletedTask;

    /// <inheritdoc/>
    public Task OnDialogClosedAsync(
        IDialogResult? dialogResult,
        CancellationToken cancellationToken
    ) => Task.CompletedTask;

    /// <inheritdoc/>
    public event AsyncEventHandler<DialogCloseEventArgs>? RequestCloseAsync;
}
