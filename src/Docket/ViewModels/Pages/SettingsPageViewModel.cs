using Lucide.Avalonia;

namespace Docket.ViewModels.Pages;

public class SettingsPageViewModel : PageViewModel
{
    public override bool IsFooter { get; protected set; } = true;

    public override LucideIconKind IconKind { get; protected set; } = LucideIconKind.Settings;
}
