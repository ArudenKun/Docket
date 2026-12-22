using AsyncNavigation.Abstractions;
using Avalonia;
using Avalonia.Controls;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ReactiveUI;
using ReactiveUI.Primitives.Disposables;
using Volo.Abp.DependencyInjection;

namespace Docket.Views;

/// <summary>A ReactiveUI <see cref="DocketReactiveUserControl"/> that implements <see cref="IViewFor{TViewModel}"/>.</summary>
/// <typeparam name="TViewModel">ViewModel type.</typeparam>
[System.Diagnostics.DebuggerDisplay("DocketReactiveUserControl: {ViewModel}")]
public class DocketReactiveUserControl<TViewModel> : DocketReactiveUserControl, IViewFor<TViewModel>
    where TViewModel : class
{
    /// <inheritdoc cref="IViewFor{TViewModel}.ViewModel"/>
    [DisablePropertyInjection]
    public TViewModel? ViewModel
    {
        get => (TViewModel?)GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    /// <inheritdoc/>
    [DisablePropertyInjection]
    object? IViewFor.ViewModel
    {
        get => ViewModel;
        set => ViewModel = (TViewModel?)value;
    }

    /// <inheritdoc/>
    protected override bool IsValidViewModelValue(object? value) => value is null or TViewModel;
}

/// <summary>A non-generic ReactiveUI <see cref="DocketReactiveUserControl"/> base that owns the Avalonia view model property.</summary>
[System.Diagnostics.DebuggerDisplay("DocketReactiveUserControl: {ToString(),nq}")]
public class DocketReactiveUserControl : UserControl, IView, IViewFor, ITransientDependency
{
    /// <summary>Identifies the ViewModel dependency property for a ReactiveUserControl.</summary>
    /// <remarks>This property enables data binding of a view model to a ReactiveUserControl instance in
    /// Avalonia applications. It is typically used to associate a view model with the control for reactive UI
    /// scenarios.</remarks>
    public static readonly StyledProperty<object?> ViewModelProperty = AvaloniaProperty.Register<
        DocketReactiveUserControl,
        object?
    >(nameof(IViewFor.ViewModel));

    /// <summary>Holds the view model value filter so the property-changed path allocates nothing.</summary>
    private readonly Func<object?, bool> _isValidViewModelValue;

    /// <summary>Initializes a new instance of the <see cref="DocketReactiveUserControl"/> class.</summary>
    /// <remarks>When the control is activated, this constructor ensures that any activation logic defined in
    /// the associated ViewModel is also executed, provided the ViewModel implements IActivatableViewModel. This enables
    /// coordinated activation and deactivation between the view and its ViewModel, which is useful for managing
    /// resources and subscriptions in reactive UI scenarios.</remarks>
    public DocketReactiveUserControl()
    {
        _isValidViewModelValue = IsValidViewModelValue;
        ForwardActivation(this, ViewModelProperty);
        this.WhenActivated(Bind);
    }

    public ITransientCachedServiceProvider LazyServiceProvider { get; init; } = null!;

    protected IServiceProvider ServiceProvider =>
        LazyServiceProvider.GetRequiredService<IServiceProvider>();

    protected ILoggerFactory LoggerFactory =>
        LazyServiceProvider.GetRequiredService<ILoggerFactory>();

    protected ILogger Logger =>
        LazyServiceProvider.GetService<ILogger>(_ =>
            LoggerFactory.CreateLogger(GetType().FullName!)
        );

    /// <inheritdoc/>
    /// <remarks>Implemented explicitly so <c>ReactiveUserControl&lt;TViewModel&gt;</c> can expose the only public
    /// <c>ViewModel</c> property; two public properties of that name and differing types would make ReactiveUI's
    /// resolution of it by name throw <see cref="System.Reflection.AmbiguousMatchException"/>.</remarks>
    [DisablePropertyInjection]
    object? IViewFor.ViewModel
    {
        get => GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    [DisablePropertyInjection]
    object? IView.DataContext
    {
        get => GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    protected virtual void Bind(MultipleDisposable disposables) { }

    /// <inheritdoc/>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        ArgumentNullException.ThrowIfNull(change);
        base.OnPropertyChanged(change);

        Apply(this, change, ViewModelProperty, _isValidViewModelValue);
    }

    /// <summary>Determines whether the specified value is valid for the view model property.</summary>
    /// <param name="value">The value to validate.</param>
    /// <returns><see langword="true"/> when the value can be assigned to <see cref="ViewModelProperty"/>; otherwise, <see langword="false"/>.</returns>
    protected virtual bool IsValidViewModelValue(object? value) => true;

    /// <summary>Forwards the view's activation to its view model when the view model takes part in activation.</summary>
    /// <typeparam name="TView">The view type.</typeparam>
    /// <param name="view">The view to activate with.</param>
    /// <param name="viewModelProperty">The view's view model property.</param>
    private static void ForwardActivation<TView>(
        TView view,
        StyledProperty<object?> viewModelProperty
    )
        where TView : AvaloniaObject, IActivatableView
    {
        // The Avalonia property observable tells ReactiveUI when the view model changes.
        // Without it, ReactiveUI finds the view model by reflection, which trimming can break.
        _ = view.WhenActivated(view.GetObservable(viewModelProperty));
    }

    /// <summary>Propagates a change between the view model property and the data context.</summary>
    /// <param name="view">The view whose property changed.</param>
    /// <param name="change">The property change to propagate.</param>
    /// <param name="viewModelProperty">The view's view model property.</param>
    /// <param name="isValidViewModelValue">
    /// Decides whether an incoming data context may become the view model. Callers pass a delegate held for the life of
    /// the view, because this runs for every property change.
    /// </param>
    private static void Apply(
        StyledElement view,
        AvaloniaPropertyChangedEventArgs change,
        StyledProperty<object?> viewModelProperty,
        Func<object?, bool> isValidViewModelValue
    )
    {
        if (
            change.Property == StyledElement.DataContextProperty
            && ReferenceEquals(change.OldValue, view.GetValue(viewModelProperty))
            && isValidViewModelValue(change.NewValue)
        )
        {
            view.SetCurrentValue(viewModelProperty, change.NewValue);
        }
        else if (
            change.Property == viewModelProperty
            && ReferenceEquals(change.OldValue, view.DataContext)
        )
        {
            view.SetCurrentValue(StyledElement.DataContextProperty, change.NewValue);
        }
    }
}
