using System.ComponentModel;
using Alder.Avalonia.Controls;
using Docket.Authentication;
using Docket.Navigation.Regions;
using Docket.Tasks;
using Docket.Views;
using Humanizer;
using Microsoft.Extensions.Logging;
using ReactiveUI;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Signals;
using ReactiveUI.SourceGenerators;
using Validly;
using Validly.Validators;
using Volo.Abp;

namespace Docket.ViewModels;

[Validatable(NoAutoValidators = true)]
public partial class LoginViewModel : NavigationViewModel
{
    private readonly AuthService _authService;
    private readonly IObservable<bool> _canLogin;
    private bool _emailTouched;
    private bool _passwordTouched;

    public LoginViewModel(AuthService authService)
    {
        _authService = authService;

        var validInput = this.WhenAnyValue(
            x => x.EmailAddress,
            x => x.Password,
            x => x.HasErrors,
            (emailAddress, password, hasErrors) =>
                !hasErrors
                && !string.IsNullOrWhiteSpace(emailAddress)
                && !string.IsNullOrWhiteSpace(password)
        );

        var isBusy = Signal
            .FromEventPattern<PropertyChangedEventHandler, PropertyChangedEventArgs>(
                handler => LocalTaskRunner.PropertyChanged += handler,
                handler => LocalTaskRunner.PropertyChanged -= handler
            )
            .Where(e =>
                string.IsNullOrEmpty(e.EventArgs.PropertyName)
                || e.EventArgs.PropertyName == nameof(BusyTaskRunner.IsBusy)
            )
            .Select(_ => LocalTaskRunner.IsBusy)
            .StartWith(LocalTaskRunner.IsBusy)
            .DistinctUntilChanged();

        _canLogin = validInput
            .CombineLatest(isBusy, (isValid, isBusy) => isValid && !isBusy)
            .DistinctUntilChanged();
    }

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
    private async Task Login()
    {
        if (
            LocalTaskRunner.IsBusy
            || HasErrors
            || string.IsNullOrWhiteSpace(EmailAddress)
            || string.IsNullOrWhiteSpace(Password)
        )
        {
            Logger.LogDebug(
                "Ignoring sign in request because validation or busy state prevents it"
            );
            return;
        }


        await SetBusyAsync(
            async ct =>
            {
                await Task.Delay(5.Seconds());

                LoginError = null;
                Logger.LogInformation(
                    "Sign in attempt started for {PrincipalKind}",
                    SelectedAuthType
                );

                try
                {
                    var result = await _authService.SignInAsync(
                        SelectedAuthType,
                        EmailAddress,
                        Password,
                        ct
                    );
                    if (!result.IsSuccess)
                    {
                        HandleLoginFailure(result.Failure ?? AuthFailureReason.Unknown);
                        return;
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

    private void HandleLoginFailure(AuthFailureReason reason)
    {
        Logger.LogWarning(
            "Sign in failed for {PrincipalKind} with reason {Reason}",
            SelectedAuthType,
            reason
        );
        ShowLoginError(GetLoginFailureMessage(reason));
    }

    private static string GetLoginFailureMessage(AuthFailureReason reason) =>
        reason switch
        {
            AuthFailureReason.InvalidCredentials =>
                "Sign in failed. Please check your email address and password.",
            AuthFailureReason.ServerUnavailable =>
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
