using Alder.Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Docket.ViewModels.Modals;

namespace Docket.Tests;

public sealed class ModalServiceTests
{
    [AvaloniaFact]
    public async Task ShowAsync_returns_a_completed_result_and_disposes_the_dialog_scope()
    {
        using var harness = new ModalTestHarness<TestModalViewModel>("modal-completed-test");
        var options = new DialogOptions { Title = "Test" };

        var showTask = harness.Service.ShowAsync<TestModalViewModel, string, int>(42, options);
        var dialog = harness.Dialog;

        Assert.Equal(42, dialog.Parameter);
        Assert.Same(options, harness.Presenter.Options);
        Assert.True(await dialog.CompleteAsync("done"));
        Assert.False(await dialog.CompleteAsync("again"));

        var result = await showTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(result.IsCompleted);
        Assert.Equal("done", result.Value);
        Assert.Equal(1, harness.Presenter.CloseCount);
        Assert.True(dialog.Disposed);
    }

    [AvaloniaFact]
    public async Task ShowAsync_supports_resultless_dialogs()
    {
        using var harness = new ModalTestHarness<PlainModalViewModel>("modal-plain-test");

        var showTask = harness.Service.ShowAsync<PlainModalViewModel>();
        var dialog = harness.Dialog;

        Assert.True(await dialog.CompleteAsync());
        await showTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(1, harness.Presenter.CloseCount);
        Assert.True(dialog.Disposed);
    }

    [AvaloniaFact]
    public async Task ShowAsync_returns_dismissed_when_the_dialog_is_closed_externally()
    {
        using var harness = new ModalTestHarness<TestModalViewModel>("modal-external-test");

        var showTask = harness.Service.ShowAsync<TestModalViewModel, string>();
        var dialog = harness.Dialog;

        harness.Presenter.CloseExternally();

        var result = await showTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(result.IsCompleted);
        Assert.Null(result.Value);
        Assert.Equal(0, harness.Presenter.CloseCount);
        Assert.True(dialog.Disposed);
    }

    [AvaloniaFact]
    public async Task Canceling_show_closes_the_modal_and_throws()
    {
        using var harness = new ModalTestHarness<TestModalViewModel>("modal-cancel-test");
        using var cancellation = new CancellationTokenSource();

        var showTask = harness.Service.ShowAsync<TestModalViewModel, string>(
            cancellationToken: cancellation.Token
        );
        var dialog = harness.Dialog;

        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => showTask.WaitAsync(TimeSpan.FromSeconds(5))
        );
        Assert.Equal(1, harness.Presenter.CloseCount);
        Assert.True(dialog.Disposed);
    }

    [AvaloniaFact]
    public async Task Canceling_after_the_dialog_already_closed_returns_its_result()
    {
        using var harness = new ModalTestHarness<TestModalViewModel>("modal-cancel-closed-test");
        using var cancellation = new CancellationTokenSource();

        var showTask = harness.Service.ShowAsync<TestModalViewModel, string>(
            cancellationToken: cancellation.Token
        );
        var dialog = harness.Dialog;

        Assert.True(await dialog.CompleteAsync("done"));
        cancellation.Cancel();

        var result = await showTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(result.IsCompleted);
        Assert.Equal("done", result.Value);
        Assert.Equal(1, harness.Presenter.CloseCount);
        Assert.True(dialog.Disposed);
    }

    [AvaloniaFact]
    public async Task Canceling_before_show_does_not_open_a_modal()
    {
        using var harness = new ModalTestHarness<TestModalViewModel>("modal-precancel-test");
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () =>
                harness.Service.ShowAsync<TestModalViewModel, string>(
                    cancellationToken: cancellation.Token
                )
        );

        Assert.Null(harness.Presenter.View);
        Assert.Equal(0, harness.Presenter.CloseCount);
    }

    [AvaloniaFact]
    public async Task Presenter_failure_disposes_the_dialog_and_removes_it()
    {
        using var harness = new ModalTestHarness<TestModalViewModel>("modal-failure-test");
        harness.Presenter.ShowException = new InvalidOperationException("boom");

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => harness.Service.ShowAsync<TestModalViewModel, string>()
        );

        var dialog = harness.Dialog;
        Assert.True(dialog.Disposed);
        Assert.False(await dialog.CompleteAsync("late"));
    }

    private sealed class TestModalViewModel
        : ModalViewModel<string>,
            IModalParameter<int>,
            IDisposable
    {
        public int Parameter { get; private set; }

        public bool Disposed { get; private set; }

        public Task OnModalOpenedAsync(
            int parameter,
            CancellationToken cancellationToken
        )
        {
            Parameter = parameter;
            return Task.CompletedTask;
        }

        public Task<bool> CompleteAsync(string value) => CloseAsync(value);

        public void Dispose() => Disposed = true;
    }

    private sealed class PlainModalViewModel : ModalViewModel, IDisposable
    {
        public bool Disposed { get; private set; }

        public Task<bool> CompleteAsync() => CloseAsync();

        public void Dispose() => Disposed = true;
    }
}
