using AsyncNavigation;
using Microsoft.Extensions.Logging;
using ReactiveUI.SourceGenerators;
using Validly;
using Validly.Validators;

namespace Docket.ViewModels;

[Validatable(NoAutoValidators = true)]
public partial class MainViewModel : NavigationViewModel
{
    [CustomValidation]
    [Reactive]
    public partial string Greeting { get; set; } = "Welcome to Main View!";

    IEnumerable<ValidationMessage> IMainViewModelCustomValidation.ValidateGreeting()
    {
        if (Greeting is not { Length: > 5 })
        {
            yield return new ValidationMessage(
                "Characters must be 6 characters long",
                "Docket.Validations.GreetingLength"
            );
        }
    }

    public override async Task OnNavigatedToAsync(NavigationContext context)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(2), context.CancellationToken);
        }
        catch (OperationCanceledException e)
        {
            Logger.LogInformation(e, "Navigation Cancelled");
        }
    }
}
