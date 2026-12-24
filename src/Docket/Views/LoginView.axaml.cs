using Avalonia.Interactivity;
using Docket.ViewModels;

namespace Docket.Views;

public partial class LoginView : DocketReactiveUserControl<LoginViewModel>
{
    public LoginView()
    {
        InitializeComponent();
    }

    private void OnAccountFieldLostFocus(object? sender, RoutedEventArgs e) =>
        ViewModel?.MarkEmailTouched();

    private void OnPasswordFieldLostFocus(object? sender, RoutedEventArgs e) =>
        ViewModel?.MarkPasswordTouched();
}
