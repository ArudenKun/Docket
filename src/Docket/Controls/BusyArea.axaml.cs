using System.ComponentModel;
using Alder.Avalonia.Controls;
using Avalonia;
using Avalonia.Controls;
using Docket.Tasks;

namespace Docket.Controls;

public partial class BusyArea : UserControl
{
    public static readonly StyledProperty<BusyTaskRunner?> TaskRunnerProperty =
        AvaloniaProperty.Register<BusyArea, BusyTaskRunner?>(nameof(TaskRunner));

    public static readonly StyledProperty<bool> IsBusyProperty = AvaloniaProperty.Register<
        BusyArea,
        bool
    >(nameof(IsBusy), defaultValue: false);

    public static readonly StyledProperty<string?> BusyTextProperty = AvaloniaProperty.Register<
        BusyArea,
        string?
    >(nameof(BusyText), defaultValue: null);

    public static readonly StyledProperty<AiLoaderVariant> VariantProperty =
        AvaloniaProperty.Register<BusyArea, AiLoaderVariant>(
            nameof(Variant),
            defaultValue: AiLoaderVariant.Ring
        );

    private BusyTaskRunner? _subscribedRunner;
    private bool _isAttached;

    public BusyArea()
    {
        InitializeComponent();
    }

    public BusyTaskRunner? TaskRunner
    {
        get => GetValue(TaskRunnerProperty);
        set => SetValue(TaskRunnerProperty, value);
    }

    public bool IsBusy
    {
        get => GetValue(IsBusyProperty);
        set => SetValue(IsBusyProperty, value);
    }

    public string? BusyText
    {
        get => GetValue(BusyTextProperty);
        set => SetValue(BusyTextProperty, value);
    }

    public AiLoaderVariant Variant
    {
        get => GetValue(VariantProperty);
        set => SetValue(VariantProperty, value);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _isAttached = true;
        SynchronizeRunner();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _isAttached = false;
        Unsubscribe();
        ResetState();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        ArgumentNullException.ThrowIfNull(change);
        base.OnPropertyChanged(change);

        if (change.Property == TaskRunnerProperty)
        {
            if (_isAttached)
            {
                SynchronizeRunner();
            }
            else
            {
                SyncValues(change.NewValue as BusyTaskRunner);
            }
        }
    }

    private void SynchronizeRunner()
    {
        var runner = TaskRunner;

        if (!ReferenceEquals(_subscribedRunner, runner))
        {
            if (_subscribedRunner is not null)
            {
                _subscribedRunner.PropertyChanged -= OnRunnerPropertyChanged;
            }

            _subscribedRunner = runner;

            if (runner is not null)
            {
                runner.PropertyChanged += OnRunnerPropertyChanged;
            }
        }

        SyncValues(runner);
    }

    private void Unsubscribe()
    {
        if (_subscribedRunner is null)
            return;

        _subscribedRunner.PropertyChanged -= OnRunnerPropertyChanged;
        _subscribedRunner = null;
    }

    private void OnRunnerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not BusyTaskRunner runner)
            return;

        if (
            string.IsNullOrEmpty(e.PropertyName)
            || e.PropertyName == nameof(BusyTaskRunner.IsBusy)
        )
        {
            IsBusy = runner.IsBusy;
        }

        if (
            string.IsNullOrEmpty(e.PropertyName)
            || e.PropertyName == nameof(BusyTaskRunner.BusyText)
        )
        {
            BusyText = runner.BusyText;
        }
    }

    private void SyncValues(BusyTaskRunner? runner)
    {
        IsBusy = runner?.IsBusy ?? false;
        BusyText = runner?.BusyText ?? string.Empty;
    }

    private void ResetState()
    {
        IsBusy = false;
        BusyText = string.Empty;
    }
}
