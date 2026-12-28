using Jeek.Avalonia.Localization;
using ReactiveUI;
using ReactiveUI.SourceGenerators;

namespace Docket.ViewModels.Modals;

public partial class KanbanLaneModalViewModel
    : ModalViewModel<KanbanLaneModalDraft>,
        IModalParameter<KanbanLaneModalInput>
{
    [Reactive]
    public partial string Title { get; set; } = string.Empty;

    [Reactive]
    public partial string ColorText { get; set; } = string.Empty;

    private string? _titleError;

    public string? TitleError
    {
        get => _titleError;
        private set
        {
            if (string.Equals(_titleError, value, StringComparison.Ordinal))
                return;

            this.RaiseAndSetIfChanged(ref _titleError, value);
            this.RaisePropertyChanged(nameof(HasTitleError));
        }
    }

    public bool HasTitleError => !string.IsNullOrWhiteSpace(TitleError);

    private string? _colorError;

    public string? ColorError
    {
        get => _colorError;
        private set
        {
            if (string.Equals(_colorError, value, StringComparison.Ordinal))
                return;

            this.RaiseAndSetIfChanged(ref _colorError, value);
            this.RaisePropertyChanged(nameof(HasColorError));
        }
    }

    public bool HasColorError => !string.IsNullOrWhiteSpace(ColorError);

    public Task OnModalOpenedAsync(
        KanbanLaneModalInput parameter,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(parameter);

        Title = parameter.Title;
        ColorText = parameter.ColorText;
        TitleError = null;
        ColorError = null;
        return Task.CompletedTask;
    }

    [ReactiveCommand]
    private async Task Save()
    {
        TitleError = string.IsNullOrWhiteSpace(Title)
            ? Localizer.Get(LocaleKeys.Pages_Kanban_Validation_TitleRequired)
            : null;

        var color = ColorText.Trim();
        ColorError =
            color.Length > 0 && !Avalonia.Media.Color.TryParse(color, out _)
                ? Localizer.Get(LocaleKeys.Pages_Kanban_Validation_ColorInvalid)
                : null;

        if (HasTitleError || HasColorError)
            return;

        await CloseAsync(new KanbanLaneModalDraft(Title.Trim(), color));
    }

    [ReactiveCommand]
    private async Task Cancel() => await DismissAsync();
}
