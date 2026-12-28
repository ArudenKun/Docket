using Alder.Avalonia.Controls;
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

        public bool RemoveRegion(RegionId regionId)
        {
            if (!regionManager.TryGetRegion(regionId.Value, out var region))
                return false;

            AlderTransitioningContentControl? control = null;
            if (
                region is AlderTransitioningContentRegion transitioningRegion
                && transitioningRegion.RegionControlAccessor.TryGet(out var regionControl)
            )
            {
                control = regionControl;

                // Clearing the attached property removes this control's registration. It also
                // prevents a view retained by navigation history from holding onto the old region.
                AsyncNavigation.Avalonia.RegionManager.SetRegionName(control, string.Empty);
            }

            // In case the control is already gone or the attached property was not set, make
            // sure the manager also drops the region entry before disposing it.
            regionManager.TryRemoveRegion(regionId.Value, out _);
            region.Dispose();

            if (control is not null)
            {
                control.Tag = null;
                control.ContentTemplate = null;
                control.Content = null;
            }

            return true;
        }
    }

    extension(Type type)
    {
        public ViewId GetViewId() => ViewId.From(type.GetFullNameWithAssemblyName());
    }
}
