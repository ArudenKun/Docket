using AsyncNavigation;
using Docket.Navigation.Regions;
using Docket.Views;

namespace Docket.Navigation.Interceptors;

public sealed class MainViewRegionCleanupInterceptor : NavigationInterceptor
{
    private static readonly ViewId MainViewId = typeof(MainView).GetViewId();

    public override Task OnNavigatedAsync(NavigationContext context)
    {
        if (
            context.RegionName == RegionId.MainWindow.Value
            && context.ViewName != MainViewId.Value
        )
        {
            RegionManager.RemoveRegion(RegionId.Main);
        }

        return Task.CompletedTask;
    }
}
