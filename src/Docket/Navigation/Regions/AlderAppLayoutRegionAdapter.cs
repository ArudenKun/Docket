using Alder.Avalonia.Controls;
using AsyncNavigation;
using AsyncNavigation.Abstractions;

namespace Docket.Navigation.Regions;

public class AlderAppLayoutRegionAdapter : RegionAdapterBase<AlderAppLayout>
{
    public override IRegion CreateRegion(
        string name,
        AlderAppLayout control,
        IServiceProvider serviceProvider,
        bool? useCache
    ) => new AlderAppLayoutRegion(name, control, serviceProvider, useCache);
}
