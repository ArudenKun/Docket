using AsyncNavigation.Abstractions;
using Docket.Navigation.Regions;
using Docket.Views;
using Microsoft.Extensions.Logging;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Async.Helpers;
using ReactiveUI.Primitives.Disposables;
using ReactiveUI.Primitives.Extensions;
using ReactiveUI.SourceGenerators;
using Volo.Abp.DependencyInjection;

namespace Docket.ViewModels;

public partial class MainWindowViewModel : ViewModel, ISingletonDependency
{
    public MainWindowViewModel(IRegionManager regionManager)
    {
        RegionManager = regionManager;
    }

    protected IRegionManager RegionManager { get; }

    [Reactive]
    public partial string Greeting { get; set; } = "Welcome to Avalonia!";
}
