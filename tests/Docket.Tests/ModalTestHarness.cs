using Alder.Avalonia.Controls;
using AsyncNavigation.Abstractions;
using Avalonia.Controls;
using Docket.Framework;
using Docket.ViewModels.Modals;
using Docket.Views;
using Microsoft.Extensions.DependencyInjection;

namespace Docket.Tests;

public sealed class FakeModalPresenter : IModalPresenter
{
    private readonly TaskCompletionSource _closed = new(
        TaskCreationOptions.RunContinuationsAsynchronously
    );

    public Control? View { get; private set; }

    public DialogOptions? Options { get; private set; }

    public int CloseCount { get; private set; }

    public Exception? ShowException { get; set; }

    public Task ShowAsync(Control view, DialogOptions options)
    {
        View = view;
        Options = options;
        if (ShowException is { } exception)
            throw exception;

        return _closed.Task;
    }

    public void Close(Control view)
    {
        CloseCount++;
        _closed.TrySetResult();
    }

    public void CloseExternally() => _closed.TrySetResult();
}

public sealed class ModalTestHarness<TDialog> : IDisposable
    where TDialog : ModalViewModel
{
    private readonly ServiceProvider _provider;

    public ModalTestHarness(string viewId)
    {
        ModalViewRegistry.Register(typeof(TDialog), ViewId.From(viewId));
        var services = new ServiceCollection();
        services.AddTransient<TDialog>();
        services.AddKeyedTransient<IView>(
            viewId,
            (sp, _) =>
                new DocketReactiveUserControl<TDialog>
                {
                    ViewModel = sp.GetRequiredService<TDialog>(),
                }
        );
        _provider = services.BuildServiceProvider();
        Presenter = new FakeModalPresenter();
        Service = new ModalService(_provider, Presenter);
    }

    public FakeModalPresenter Presenter { get; }

    public ModalService Service { get; }

    public TDialog Dialog => ((DocketReactiveUserControl<TDialog>)Presenter.View!).ViewModel!;

    public void Dispose() => _provider.Dispose();
}
