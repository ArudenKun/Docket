using System.ComponentModel;
using Alder.Avalonia.Controls;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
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

            ToastHandle? toast = null;
            toast = Toast.Show(
                new ToastOptions(message)
                {
                    ActionText = "Dismiss",
                    // ReSharper disable once AccessToModifiedClosure
                    Action = ReactiveCommand.Create(() => toast?.Close()),
                }
            );
        }

        return shouldCatch;
    }
}
