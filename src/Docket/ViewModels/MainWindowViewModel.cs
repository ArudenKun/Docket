using Microsoft.Extensions.Logging;
using ReactiveUI.SourceGenerators;
using Volo.Abp.DependencyInjection;

namespace Docket.ViewModels;

public partial class MainWindowViewModel : ViewModel, ISingletonDependency
{
    public MainWindowViewModel(ILogger<MainWindowViewModel> logger)
    {
        logger.LogInformation("Created MainVWindowViewMOdel");
    }

    [Reactive]
    public partial string Greeting { get; set; } = "Welcome to Avalonia!";
}
