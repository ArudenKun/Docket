using System.Diagnostics;
using AsyncNavigation.Abstractions;
using Avalonia.Interactivity;
using Docket.Authentication;
using Docket.Navigation.Regions;
using Docket.ViewModels;
using Microsoft.Extensions.Logging;
using ReactiveMarbles.Extensions.Hosting.Avalonia;

namespace Docket.Views;

[DebuggerDisplay("Title = {Title,nq}")]
public partial class MainWindow : DocketReactiveWindow<MainWindowViewModel>, IAvaloniaShell
{
    private readonly IRegionManager _regionManager;
    private readonly UserActivityMonitor _activityMonitor;
    private IDisposable? _activitySubscription;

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

    protected override async void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);

        _activitySubscription ??= _activityMonitor.Attach(this);

        try
        {
            await _regionManager.RequestNavigateAsync<MainView>(RegionId.MainWindow);
        }
        catch (Exception exception)
        {
            Logger.LogError(exception, "Error during navigation");
            throw;
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _activitySubscription?.Dispose();
        _activitySubscription = null;
        base.OnClosed(e);
    }
}
