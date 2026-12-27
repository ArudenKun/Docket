using AsyncNavigation.Abstractions;
using Docket.Navigation.Regions;
using Docket.Tasks;
using Docket.Views;
using Microsoft.Extensions.Logging;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Disposables;
using Volo.Abp.DependencyInjection;

namespace Docket.ViewModels;

public partial class MainWindowViewModel : ViewModel, ISingletonDependency
{
    private readonly RootTaskRunner _rootTaskRunner;

    public MainWindowViewModel(IRegionManager regionManager, RootTaskRunner rootTaskRunner)
    {
        RegionManager = regionManager;
        _rootTaskRunner = rootTaskRunner;
    }

    protected IRegionManager RegionManager { get; }

    public override RootTaskRunner RootTaskRunner => _rootTaskRunner;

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
