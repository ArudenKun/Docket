using System.ComponentModel;
using AtomUI.Desktop.Controls;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ReactiveUI;
using ReactiveUI.Primitives.Disposables;
using Volo.Abp;
using Volo.Abp.DependencyInjection;

namespace Docket.ViewModels;

public abstract partial class ViewModel
    : ReactiveObject,
        IActivatableViewModel,
        INotifyDataErrorInfo,
        ITransientDependency
{
    protected ViewModel()
    {
        this.WhenActivated(disposables =>
        {
            AttachValidation(disposables);
            Bind(disposables);
        });
    }

    #region Properties

    public required ITransientCachedServiceProvider LazyServiceProvider { protected get; init; }

    protected IServiceProvider ServiceProvider =>
        LazyServiceProvider.GetRequiredService<IServiceProvider>();

    protected ILoggerFactory LoggerFactory =>
        LazyServiceProvider.GetRequiredService<ILoggerFactory>();

    protected ILogger Logger =>
        LazyServiceProvider.GetService<ILogger>(_ =>
            LoggerFactory.CreateLogger(GetType().FullName!)
        );

    public ViewModelActivator Activator { get; } = new();

    #endregion

    protected virtual void Bind(MultipleDisposable disposables) { }

    protected virtual bool LogException(
        Exception? ex,
        bool shouldCatch = false,
        bool shouldDisplay = false
    )
    {
        if (ex is null)
            return shouldCatch;

        Logger.LogException(ex);

        if (shouldDisplay)
        {
            var message = ex is IUserFriendlyException or IBusinessException
                ? ex.Message
                : "An unexpected error occurred. Please try again.";

            GetBasicManager()
                ?.Show(
                    new Notification(type: NotificationType.Error, title: "Error", content: message)
                );
        }

        return shouldCatch;
    }

    private WindowNotificationManager? _basicManager;

    private bool _isPauseOnHover = true;

    protected WindowNotificationManager? GetBasicManager()
    {
        var manager = GetManager(ref _basicManager, NotificationPosition.TopRight);
        if (manager is not null)
        {
            manager.IsPauseOnHover = _isPauseOnHover;
        }
        return manager;
    }

    private WindowNotificationManager? GetManager(
        ref WindowNotificationManager? manager,
        NotificationPosition position
    )
    {
        if (manager is not null)
        {
            return manager;
        }

        var topLevel = TopLevel.GetTopLevel(
            Application
                .Current!.ApplicationLifetime!.As<IClassicDesktopStyleApplicationLifetime>()
                .MainWindow
        );
        if (topLevel is null)
        {
            return null;
        }

        manager = new WindowNotificationManager(topLevel) { MaxItems = 0, Position = position };
        return manager;
    }
}
