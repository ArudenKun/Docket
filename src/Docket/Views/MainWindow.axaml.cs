using System.Diagnostics;
using AsyncNavigation.Abstractions;
using Avalonia.Interactivity;
using Docket.Navigation.Regions;
using Docket.ViewModels;
using Microsoft.Extensions.Logging;
using ReactiveMarbles.Extensions.Hosting.Avalonia;

namespace Docket.Views;

[DebuggerDisplay("Title = {Title,nq}")]
public partial class MainWindow : ReactiveAlderWindow<MainWindowViewModel>, IAvaloniaShell
{
    private readonly IRegionManager _regionManager;

    public MainWindow(MainWindowViewModel viewModel, IRegionManager regionManager)
    {
        _regionManager = regionManager;
        ViewModel = viewModel;
        InitializeComponent();
    }

    protected override async void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);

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
}
