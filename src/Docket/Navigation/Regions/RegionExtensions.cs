using AsyncNavigation.Abstractions;
using AsyncNavigation.Core;
using Docket.Views;

namespace Docket.Navigation.Regions;

public static class RegionExtensions
{
    extension(IRegionManager regionManager)
    {
        public Task<NavigationResult> RequestNavigateAsync<TView>(
            RegionId regionId,
            INavigationParameters? navigationParameters = null,
            bool replay = false,
            CancellationToken cancellationToken = default
        )
            where TView : IView =>
            regionManager.RequestNavigateAsync(
                regionId.Value,
                typeof(TView).GetViewId().Value,
                navigationParameters,
                replay,
                cancellationToken
            );

        public Task<NavigationResult> RequestNavigateAsync<TView>(
            RegionId regionId,
            Func<INavigationParameters, INavigationParameters> configure,
            bool replay = false,
            CancellationToken cancellationToken = default
        )
            where TView : IView =>
            regionManager.RequestNavigateAsync(
                regionId.Value,
                typeof(TView).GetViewId().Value,
                configure?.Invoke(new NavigationParameters()),
                replay,
                cancellationToken
            );

        public Task<NavigationResult> RequestNavigateAsync(
            RegionId regionId,
            ViewId viewId,
            INavigationParameters? navigationParameters = null,
            bool replay = false,
            CancellationToken cancellationToken = default
        ) =>
            regionManager.RequestNavigateAsync(
                regionId.Value,
                viewId.Value,
                navigationParameters,
                replay,
                cancellationToken
            );

        public Task<NavigationResult> RequestNavigateAsync(
            RegionId regionId,
            ViewId viewId,
            Func<INavigationParameters, INavigationParameters> configure,
            bool replay = false,
            CancellationToken cancellationToken = default
        ) =>
            regionManager.RequestNavigateAsync(
                regionId.Value,
                viewId.Value,
                configure.Invoke(new NavigationParameters()),
                replay,
                cancellationToken
            );

        public IRegion GetRegion(RegionId regionId) =>
            regionManager.TryGetRegion(regionId.Value, out var region)
                ? region
                : throw new ArgumentOutOfRangeException(
                    nameof(regionId),
                    $"{regionId} is not registered"
                );

        public ViewId? GetCurrentViewId(RegionId regionId) =>
            regionManager.TryGetRegion(regionId.Value, out var region)
            && region is ICurrentViewProvider currentViewProvider
                ? currentViewProvider.CurrentViewId
                : null;
    }

    extension(Type type)
    {
        public ViewId GetViewId() => ViewId.From(type.GetFullNameWithAssemblyName());
    }
}
