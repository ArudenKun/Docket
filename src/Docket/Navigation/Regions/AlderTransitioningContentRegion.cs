using Alder.Avalonia.Controls;
using AsyncNavigation;
using AsyncNavigation.Core;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;

namespace Docket.Navigation.Regions;

public class AlderTransitioningContentRegion
    : RegionBase<AlderTransitioningContentRegion, AlderTransitioningContentControl>
{
    public AlderTransitioningContentRegion(
        string name,
        AlderTransitioningContentControl control,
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

    protected override void InitializeOnRegionCreated(AlderTransitioningContentControl control)
    {
        control.Tag = this;
        control.ContentTemplate = new FuncDataTemplate<NavigationContext>(
            (context, _) => context?.IndicatorHost.Value?.Host as Control
        );

        control.Bind(
            ContentControl.ContentProperty,
            CompiledBinding.Create<RegionContext, NavigationContext?>(
                x => x.Selected,
                _context,
                null,
                BindingMode.TwoWay
            )
        );
    }

    public override Task ProcessActivateAsync(NavigationContext navigationContext)
    {
        _context.Selected = navigationContext;
        return Task.CompletedTask;
    }

    public override Task ProcessDeactivateAsync(NavigationContext? navigationContext)
    {
        if (navigationContext is null || ReferenceEquals(_context.Selected, navigationContext))
            _context.Selected = null;
        return Task.CompletedTask;
    }

    public override void Dispose()
    {
        base.Dispose();
        _context.Selected = null;
        RegionControlAccessor.ExecuteOn(control =>
        {
            control.Content = null;
        });
    }
}
