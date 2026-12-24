using System.Diagnostics;
using AsyncNavigation.Abstractions;
using Docket.Authentication;
using Docket.Navigation.Regions;
using Docket.ViewModels;
using Microsoft.Extensions.Logging;
using ReactiveUI.Hosting.Extensions.Avalonia;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Disposables;
using ReactiveUI.Primitives.Signals;

namespace Docket.Views;

[DebuggerDisplay("Title = {Title,nq}")]
public partial class MainWindow : DocketReactiveWindow<MainWindowViewModel>, IAvaloniaShell
{
    private readonly IRegionManager _regionManager;
    private readonly UserActivityMonitor _activityMonitor;

    public MainWindow(
        MainWindowViewModel viewModel,
        IRegionManager regionManager,
        UserActivityMonitor activityMonitor
    )
    {
        _regionManager = regionManager;
        _activityMonitor = activityMonitor;
        ViewModel = viewModel;
        InitializeComponent();
    }

    protected override void Bind(MultipleDisposable disposables)
    {
        _activityMonitor.Attach(this).DisposeWith(disposables);

        _regionManager
            .RequestNavigateAsync<MainView>(RegionId.MainWindow)
            .ToSignal()
            .Take(1)
            .OnCleanup(() => Logger.LogInformation("Finished navigation of MainView"))
            .SubscribeSafeErrors(ex => Logger.LogError(ex, "Error Navigating to MainView"))
            .DisposeWith(disposables);
    }
}
