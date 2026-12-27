using System.Globalization;
using Alder.Avalonia.Controls;
using Jeek.Avalonia.Localization;
using ReactiveUI;
using ReactiveUI.SourceGenerators;

namespace Docket.ViewModels.Dialogs;

public partial class KanbanLaneDialogViewModel : DialogViewModel, IDialogContext
{
    public event EventHandler<DialogResult>? RequestClose;

    [Reactive]
    public partial string Title { get; set; } = string.Empty;

    [Reactive]
    public partial string ColorText { get; set; } = string.Empty;

    [Reactive]
    public partial string WipLimitText { get; set; } = string.Empty;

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

    private string? _wipLimitError;

    public string? WipLimitError
    {
        get => _wipLimitError;
        private set
        {
            if (string.Equals(_wipLimitError, value, StringComparison.Ordinal))
                return;

            this.RaiseAndSetIfChanged(ref _wipLimitError, value);
            this.RaisePropertyChanged(nameof(HasWipLimitError));
        }
    }

    public bool HasWipLimitError => !string.IsNullOrWhiteSpace(WipLimitError);

    public bool TryGetWipLimit(out int? wipLimit)
    {
        wipLimit = null;
        var text = WipLimitText.Trim();
        if (text.Length == 0)
            return true;

        if (
            !int.TryParse(
                text,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var parsed
            )
            || parsed <= 0
        )
        {
            return false;
        }

        wipLimit = parsed;
        return true;
    }

    [ReactiveCommand]
    private void Save()
    {
        TitleError = string.IsNullOrWhiteSpace(Title)
            ? Localizer.Get(LocaleKeys.Pages_Kanban_Validation_TitleRequired)
            : null;

        var color = ColorText.Trim();
        ColorError =
            color.Length > 0 && !Avalonia.Media.Color.TryParse(color, out _)
                ? Localizer.Get(LocaleKeys.Pages_Kanban_Validation_ColorInvalid)
                : null;

        WipLimitError = TryGetWipLimit(out _)
            ? null
            : Localizer.Get(LocaleKeys.Pages_Kanban_Validation_WipLimitInvalid);

        if (HasTitleError || HasColorError || HasWipLimitError)
            return;

        RequestClose?.Invoke(this, DialogResult.OK);
    }

    [ReactiveCommand]
    private void Cancel() => RequestClose?.Invoke(this, DialogResult.Cancel);
}
