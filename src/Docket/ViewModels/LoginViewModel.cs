using Alder.Avalonia.Controls;
using Docket.Authentication;
using Docket.Core.PocketBase;
using Docket.Navigation.Regions;
using Docket.Views;
using Microsoft.Extensions.Logging;
using PocketBase.SDK.Abstractions;
using ReactiveUI;
using ReactiveUI.Primitives;
using ReactiveUI.SourceGenerators;
using Validly;
using Validly.Validators;
using Volo.Abp;

namespace Docket.ViewModels;

[Validatable(NoAutoValidators = true)]
public partial class LoginViewModel : NavigationViewModel
{
    private readonly IObservable<bool> _canLogin;
    private bool _emailTouched;
    private bool _passwordTouched;

    public LoginViewModel(IPocketBaseClient pocketBaseClient)
    {
        PocketBaseClient = pocketBaseClient;

        _canLogin = this.WhenAnyValue(
                x => x.EmailAddress,
                x => x.Password,
                x => x.HasErrors,
                x => x.IsBusy,
                (emailAddress, password, hasErrors, isBusy) =>
                    !isBusy
                    && !hasErrors
                    && !string.IsNullOrWhiteSpace(emailAddress)
                    && !string.IsNullOrWhiteSpace(password)
            )
            .DistinctUntilChanged();
    }

    protected IPocketBaseClient PocketBaseClient { get; }

    public AuthPrincipalKind SelectedAuthType
    {
        get;
        set
        {
            if (field == value)
                return;

            field = value;
            this.RaisePropertyChanged();
            this.RaisePropertyChanged(nameof(SelectedAuthTypeKey));
            this.RaisePropertyChanged(nameof(AuthTypeDescription));
            this.RaisePropertyChanged(nameof(EmailPlaceholder));
            LoginError = null;
        }
    } = AuthPrincipalKind.User;

    public string AuthTypeDescription =>
        SelectedAuthType == AuthPrincipalKind.SuperUser
            ? "Sign in with your administrator account."
            : "Sign in with your user account.";

    public string EmailPlaceholder =>
        SelectedAuthType == AuthPrincipalKind.SuperUser ? "admin@example.com" : "user@example.com";

    public string SelectedAuthTypeKey
    {
        get => SelectedAuthType.ToKey();
        set
        {
            if (AuthPrincipalKindExtensions.FromKey(value) is { } authType)
                SelectedAuthType = authType;
        }
    }

    [Reactive]
    public partial bool IsPasswordVisible { get; set; }

    public string? LoginError
    {
        get;
        private set
        {
            if (string.Equals(field, value, StringComparison.Ordinal))
                return;

            field = value;
            this.RaisePropertyChanged();
            this.RaisePropertyChanged(nameof(HasLoginError));
        }
    }

    public bool HasLoginError => !string.IsNullOrWhiteSpace(LoginError);

    [Reactive]
    [CustomValidation]
    public partial string EmailAddress { get; set; } =
#if DEBUG
        "admin@admin.com";
#else
        string.Empty;
#endif

    [Reactive]
    [CustomValidation]
    public partial string Password { get; set; } =
#if DEBUG
        "admin@admin.com";
#else
        string.Empty;
#endif

    public void MarkEmailTouched()
    {
        if (_emailTouched)
            return;

        _emailTouched = true;
        this.RaisePropertyChanged(nameof(EmailAddress));
    }

    public void MarkPasswordTouched()
    {
        if (_passwordTouched)
            return;

        _passwordTouched = true;
        this.RaisePropertyChanged(nameof(Password));
    }

    IEnumerable<ValidationMessage> ILoginViewModelCustomValidation.ValidateEmailAddress()
    {
        if (string.IsNullOrWhiteSpace(EmailAddress))
        {
            if (_emailTouched)
            {
                yield return new ValidationMessage(
                    "Email address is required.",
                    "Docket.Validations.EmailAddressRequired"
                );
            }

            yield break;
        }

        _emailTouched = true;

        if (
            !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(
                EmailAddress.Trim()
            )
        )
        {
            yield return new ValidationMessage(
                "Enter a valid email address.",
                "Docket.Validations.EmailAddressInvalid"
            );
        }
    }

    IEnumerable<ValidationMessage> ILoginViewModelCustomValidation.ValidatePassword()
    {
        if (string.IsNullOrEmpty(Password))
        {
            if (_passwordTouched)
            {
                yield return new ValidationMessage(
                    "Password is required.",
                    "Docket.Validations.PasswordRequired"
                );
            }

            yield break;
        }

        _passwordTouched = true;
    }

    [ReactiveCommand(CanExecute = nameof(_canLogin))]
    private Task Login()
    {
        if (
            IsBusy
            || HasErrors
            || string.IsNullOrWhiteSpace(EmailAddress)
            || string.IsNullOrWhiteSpace(Password)
        )
        {
            Logger.LogDebug(
                "Ignoring sign in request because validation or busy state prevents it"
            );
            return Task.CompletedTask;
        }

        return SetBusyAsync(
            async ct =>
            {
                LoginError = null;
                Logger.LogInformation(
                    "Sign in attempt started for {PrincipalKind}",
                    SelectedAuthType
                );

                try
                {
                    if (SelectedAuthType == AuthPrincipalKind.SuperUser)
                    {
                        await PocketBaseClient.SuperUsers.AuthWithPasswordAsync(
                            EmailAddress.Trim(),
                            Password.Trim(),
                            cancellationToken: ct
                        );
                    }
                    else
                    {
                        await PocketBaseClient.Users.AuthWithPasswordAsync(
                            EmailAddress.Trim(),
                            Password,
                            cancellationToken: ct
                        );
                    }

                    Logger.LogInformation(
                        "Sign in succeeded for {PrincipalKind}; requesting navigation to MainView",
                        SelectedAuthType
                    );

                    var navigationResult = await RegionManager.RequestNavigateAsync<MainView>(
                        RegionId.MainWindow,
                        cancellationToken: ct
                    );

                    if (navigationResult is not { IsSuccessful: true })
                    {
                        if (ct.IsCancellationRequested)
                            ct.ThrowIfCancellationRequested();

                        Logger.LogWarning(
                            "Navigation to MainView after sign in failed for {PrincipalKind} with status {Status}",
                            SelectedAuthType,
                            navigationResult.Status
                        );
                        ShowLoginError(
                            "Sign in succeeded, but the main view could not be opened. Please try again."
                        );
                        return;
                    }

                    Logger.LogInformation(
                        "Navigation to MainView after sign in succeeded for {PrincipalKind}",
                        SelectedAuthType
                    );
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    Logger.LogInformation(
                        "Sign in for {PrincipalKind} was canceled",
                        SelectedAuthType
                    );
                    throw;
                }
                catch (PocketBaseException ex)
                {
                    HandleLoginFailure(ex);
                }
                catch (Exception exception)
                {
                    Logger.LogError(
                        exception,
                        "Unexpected error during sign in for {PrincipalKind}",
                        SelectedAuthType
                    );
                    ShowLoginError(GetExceptionMessage(exception));
                }
            },
            "Signing in...",
            BusyMode.IgnoreIfBusy,
            showException: false
        );
    }

    private void HandleLoginFailure(PocketBaseException ex)
    {
        var message = ex.Message;

        if (!string.IsNullOrWhiteSpace(message))
        {
            Logger.LogWarning(
                "Sign in failed for {PrincipalKind} with status {Status}: {Reason}",
                SelectedAuthType,
                ex.Status,
                message
            );
        }
        else
        {
            Logger.LogWarning(
                "Sign in failed for {PrincipalKind} with status {Status}",
                SelectedAuthType,
                ex.Status
            );
        }

        ShowLoginError(GetLoginFailureMessage(ex));
    }

    private static string GetLoginFailureMessage(PocketBaseException ex) =>
        ex.Status switch
        {
            400 or 401 or 403 => "Sign in failed. Please check your email address and password.",
            0 or 502 or 503 or 504 =>
                "Unable to reach the server. Check your connection and try again.",
            _ => "Sign in failed. Please try again.",
        };

    private static string GetExceptionMessage(Exception exception) =>
        exception is IUserFriendlyException or IBusinessException
            ? exception.Message
            : "An unexpected error occurred. Please try again.";

    private void ShowLoginError(string message)
    {
        LoginError = message;

        try
        {
            ToastHandle? toastHandle = null;
            toastHandle = Toast.Show(
                new ToastOptions(message)
                {
                    ActionText = "Dismiss",
                    // ReSharper disable once AccessToModifiedClosure
                    Action = ReactiveCommand.Create(() => toastHandle?.Close()),
                }
            );
        }
        catch (Exception exception)
        {
            Logger.LogWarning(exception, "Failed to display the login error notification");
        }
    }
}
