using Alder.Avalonia.Controls;
using Docket.Authentication;
using Docket.Navigation.Regions;
using Docket.Views;
using FluentResults;
using PocketBaseSharp;
using ReactiveUI;
using ReactiveUI.Primitives;
using ReactiveUI.SourceGenerators;
using Validly;
using Validly.Validators;

namespace Docket.ViewModels;

[Validatable(NoAutoValidators = true)]
public partial class LoginViewModel : NavigationViewModel
{
    private readonly IObservable<bool> _canLogin;

    public LoginViewModel(PocketBase pocketBase)
    {
        PocketBase = pocketBase;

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

    protected PocketBase PocketBase { get; }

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
            LoginError = null;
        }
    } = AuthPrincipalKind.Admin;

    public string SelectedAuthTypeKey
    {
        get => SelectedAuthType.ToKey();
        set
        {
            if (AuthPrincipalKindExtensions.FromKey(value) is { } authType)
                SelectedAuthType = authType;
        }
    }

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
    public partial string EmailAddress { get; set; } = string.Empty;

    [Reactive]
    [CustomValidation]
    public partial string Password { get; set; } = string.Empty;

    IEnumerable<ValidationMessage> ILoginViewModelCustomValidation.ValidateEmailAddress()
    {
        if (string.IsNullOrWhiteSpace(EmailAddress))
        {
            yield return new ValidationMessage(
                "Email address is required.",
                "Docket.Validations.EmailAddressRequired"
            );
            yield break;
        }

        if (
            !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(EmailAddress)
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
            yield return new ValidationMessage(
                "Password is required.",
                "Docket.Validations.PasswordRequired"
            );
        }
    }

    [ReactiveCommand(CanExecute = nameof(_canLogin))]
    private Task Login() =>
        SetBusyAsync(
            async cancellationToken =>
            {
                LoginError = null;

                if (!await ValidateViewModelAsync(cancellationToken))
                    return;

                if (SelectedAuthType == AuthPrincipalKind.Admin)
                {
                    var result = await PocketBase.Admin.AuthenticateWithPasswordAsync(
                        EmailAddress.Trim(),
                        Password,
                        cancellationToken: cancellationToken
                    );

                    if (!result.IsSuccess)
                    {
                        HandleLoginFailure(result);
                        return;
                    }
                }
                else
                {
                    var result = await PocketBase.User.AuthenticateWithPasswordAsync(
                        EmailAddress.Trim(),
                        Password,
                        cancellationToken: cancellationToken
                    );

                    if (!result.IsSuccess)
                    {
                        HandleLoginFailure(result);
                        return;
                    }
                }

                await RegionManager.RequestNavigateAsync<MainView>(
                    RegionId.MainWindow,
                    cancellationToken: cancellationToken
                );
            },
            "Signing in...",
            BusyMode.IgnoreIfBusy
        );

    private void HandleLoginFailure(ResultBase result)
    {
        var message = string.Join(
            Environment.NewLine,
            result
                .Errors.Select(error => error.Message)
                .Where(error => !string.IsNullOrWhiteSpace(error))
                .Distinct(StringComparer.Ordinal)
        );

        if (string.IsNullOrWhiteSpace(message))
            message = "Sign in failed. Please check your credentials and try again.";

        LoginError = message;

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
}
