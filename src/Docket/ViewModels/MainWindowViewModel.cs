using AsyncNavigation.Abstractions;
using Docket.Navigation.Regions;
using Docket.Views;
using Microsoft.Extensions.Logging;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Disposables;
using ReactiveUI.Primitives.Signals;
using Volo.Abp.DependencyInjection;

namespace Docket.ViewModels;

public partial class MainWindowViewModel : ViewModel, ISingletonDependency
{
    public MainWindowViewModel(IRegionManager regionManager)
    {
        RegionManager = regionManager;
    }

    protected IRegionManager RegionManager { get; }

    protected override void Bind(MultipleDisposable disposables)
    {
        RegionManager
            .RequestNavigateAsync<MainView>(RegionId.MainWindow)
            .ToSignal()
            .Take(1)
            .SubscribeSafeErrors(ex => Logger.LogError(ex, "Error Navigating to MainView"))
            .DisposeWith(disposables);
    }
}
