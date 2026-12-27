using Docket.Authentication;
using Lucide.Avalonia;
using ReactiveUI.SourceGenerators;

namespace Docket.ViewModels.Pages;

public partial class HomePageViewModel : PageViewModel
{
    private readonly AuthService _authService;

    public HomePageViewModel(AuthService authService)
    {
        _authService = authService;
    }

    public override string Name => LocaleKeys.Pages_Home_Name;

    public override int Order => 0;

    public override LucideIconKind IconKind { get; protected set; } = LucideIconKind.House;

    [ReactiveCommand]
    private void SignOut()
    {
        _authService.SignOut();
    }
}
