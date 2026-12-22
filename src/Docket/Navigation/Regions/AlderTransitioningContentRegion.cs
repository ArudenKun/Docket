// using Alder.Avalonia.Controls;
// using AsyncNavigation;
// using AsyncNavigation.Core;
// using Avalonia.Controls;
// using Avalonia.Controls.Templates;
// using Avalonia.Data;
// using Docket.Views;
//
// namespace Docket.Navigation.Regions;
//
// public class AlderTransitioningContentRegion
//     : RegionBase<AlderTransitioningContentRegion, AlderTransitioningContentControl>,
//         ICurrentViewProvider
// {
//     private NavigationContext? _previousContext;
//
//     public AlderTransitioningContentRegion(
//         string name,
//         AlderTransitioningContentControl control,
//         IServiceProvider serviceProvider,
//         bool? useCache
//     )
//         : base(name, control, serviceProvider)
//     {
//         EnableViewCache = useCache ?? false;
//         // Each navigation context needs its own indicator host. Single-page regions reuse one
//         // host across contexts, which breaks TransitioningContentControl's two-presenter swap.
//         IsSinglePageRegion = false;
//     }
//
//     public override NavigationPipelineMode NavigationPipelineMode =>
//         NavigationPipelineMode.RenderFirst;
//
//     public ViewId? CurrentViewId =>
//         _context.Selected?.ViewName is { Length: > 0 } viewName ? ViewId.From(viewName) : null;
//
//     protected override void InitializeOnRegionCreated(AlderTransitioningContentControl control)
//     {
//         control.Tag = this;
//         control.ContentTemplate = new FuncDataTemplate<NavigationContext>(
//             // ReSharper disable once ConditionalAccessQualifierIsNonNullableAccordingToAPIContract
//             (context, _) => context?.IndicatorHost.Value?.Host as Control
//         );
//
//         control.Bind(
//             ContentControl.ContentProperty,
//             CompiledBinding.Create<RegionContext, NavigationContext?>(
//                 x => x.Selected,
//                 _context,
//                 null,
//                 BindingMode.TwoWay
//             )
//         );
//     }
//
//     public override Task ProcessActivateAsync(NavigationContext navigationContext)
//     {
//         if (!ReferenceEquals(_context.Selected, navigationContext))
//         {
//             _previousContext = _context.Selected;
//         }
//
//         _context.Selected = navigationContext;
//         return Task.CompletedTask;
//     }
//
//     public override Task ProcessDeactivateAsync(NavigationContext? navigationContext)
//     {
//         if (navigationContext is null)
//         {
//             // GoBack/GoForward cancellation reverts with a null context. Restore the
//             // previous view only when an in-flight navigation was actually activated;
//             // a succeeded selection means there is nothing to revert.
//             if (_context.Selected is { Status: not NavigationStatus.Succeeded })
//             {
//                 _context.Selected = _previousContext;
//                 _previousContext = null;
//             }
//
//             return Task.CompletedTask;
//         }
//
//         if (!ReferenceEquals(_context.Selected, navigationContext))
//         {
//             return Task.CompletedTask;
//         }
//
//         _context.Selected =
//             navigationContext.Status == NavigationStatus.Succeeded ? null : _previousContext;
//         _previousContext = null;
//         return Task.CompletedTask;
//     }
//
//     public override void Dispose()
//     {
//         base.Dispose();
//         _previousContext = null;
//         _context.Selected = null;
//         RegionControlAccessor.ExecuteOn(control =>
//         {
//             control.Content = null;
//         });
//     }
// }
