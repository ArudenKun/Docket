using Alder.Avalonia.Controls;
using AsyncNavigation;
using AsyncNavigation.Core;

namespace Docket.Navigation.Regions;

public class AlderAppLayoutRegion : RegionBase<AlderAppLayoutRegion, AlderAppLayout>
{
    public AlderAppLayoutRegion(
        string name,
        AlderAppLayout control,
        IServiceProvider serviceProvider,
        bool? useCache
    )
        : base(name, control, serviceProvider)
    {
        EnableViewCache = useCache ?? false;
        IsSinglePageRegion = true;
    }

    public override NavigationPipelineMode NavigationPipelineMode =>
        NavigationPipelineMode.RenderFirst;

    public override Task ProcessActivateAsync(NavigationContext navigationContext)
    {
        return Task.CompletedTask;
    }

    public override Task ProcessDeactivateAsync(NavigationContext? navigationContext)
    {
        return Task.CompletedTask;
    }
}
