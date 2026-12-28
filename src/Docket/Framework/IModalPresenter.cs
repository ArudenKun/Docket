using Alder.Avalonia.Controls;
using Avalonia.Controls;
using Avalonia.Threading;
using Volo.Abp.DependencyInjection;

namespace Docket.Framework;

/// <summary>
///     Presents a modal view through Alder. Kept as a seam so modal lifecycle can be tested without a window host.
/// </summary>
public interface IModalPresenter
{
    Task ShowAsync(Control view, DialogOptions options);

    void Close(Control view);
}

[ExposeServices(typeof(IModalPresenter))]
public sealed class AlderModalPresenter : IModalPresenter, ISingletonDependency
{
    public async Task ShowAsync(Control view, DialogOptions options) =>
        await Dialog.ShowModalAsync(view, options);

    public void Close(Control view)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            Dialog.Close(view);
        }
        else
        {
            Dispatcher.UIThread.Post(() => Dialog.Close(view));
        }
    }
}
