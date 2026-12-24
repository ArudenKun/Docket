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
    private readonly UserActivityMonitor _activityMonitor;

    public MainWindow(MainWindowViewModel viewModel, UserActivityMonitor activityMonitor)
    {
        _activityMonitor = activityMonitor;
        ViewModel = viewModel;
        InitializeComponent();
    }

    protected override void Bind(MultipleDisposable disposables)
    {
        _activityMonitor.Attach(this).DisposeWith(disposables);
    }
}
