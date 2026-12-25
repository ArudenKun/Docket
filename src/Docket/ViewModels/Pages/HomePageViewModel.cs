using Jeek.Avalonia.Localization;
using Lucide.Avalonia;
using PocketBase.SDK.Abstractions;
using ReactiveUI.SourceGenerators;

namespace Docket.ViewModels.Pages;

public partial class HomePageViewModel : PageViewModel
{
    public HomePageViewModel(IPocketBaseClient pocketBaseClient)
    {
        PocketBaseClient = pocketBaseClient;
    }

    protected IPocketBaseClient PocketBaseClient { get; }

    public override string Name => Localizer.Get(LocaleKeys.Pages_Home_Name);

    public override int Order => 0;

    public override LucideIconKind IconKind { get; protected set; } = LucideIconKind.House;

    [ReactiveCommand]
    private async Task SignOutAsync()
    {
        PocketBaseClient.AuthStore.Clear();
    }
}
