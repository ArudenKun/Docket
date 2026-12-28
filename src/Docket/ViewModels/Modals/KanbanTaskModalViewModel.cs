using Docket.Core.Kanban;
using Jeek.Avalonia.Localization;
using ReactiveUI;
using ReactiveUI.SourceGenerators;

namespace Docket.ViewModels.Modals;

public partial class KanbanTaskModalViewModel
    : ModalViewModel<KanbanTaskModalDraft>,
        IModalParameter<KanbanTaskModalInput>
{
    public IReadOnlyList<string> Priorities { get; } =
    [
        TaskPriority.Low,
        TaskPriority.Medium,
        TaskPriority.High,
        TaskPriority.Urgent,
    ];

    public Func<object?, string?> TextSelector { get; } =
        value =>
            value is string priority
                ? priority switch
                {
                    TaskPriority.Low => Localizer.Get(LocaleKeys.Pages_Kanban_Priorities_Low),
                    TaskPriority.High => Localizer.Get(LocaleKeys.Pages_Kanban_Priorities_High),
                    TaskPriority.Urgent => Localizer.Get(LocaleKeys.Pages_Kanban_Priorities_Urgent),
                    _ => Localizer.Get(LocaleKeys.Pages_Kanban_Priorities_Medium),
                }
                : null;

    [Reactive]
    public partial string Title { get; set; } = string.Empty;

    [Reactive]
    public partial string Description { get; set; } = string.Empty;

    [Reactive]
    public partial string Priority { get; set; } = TaskPriority.Medium;

    [Reactive]
    public partial string TagsText { get; set; } = string.Empty;

    [Reactive]
    public partial DateOnly? DueDate { get; set; }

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

    public IReadOnlyList<string> ParsedTags =>
        [
            .. TagsText
                .Split(
                    [',', ';'],
                    StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
                )
                .Where(tag => tag.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase),
        ];

    public Task OnModalOpenedAsync(
        KanbanTaskModalInput parameter,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(parameter);

        Title = parameter.Title;
        Description = parameter.Description;
        Priority = parameter.Priority;
        TagsText = parameter.TagsText;
        DueDate = parameter.DueDate;
        TitleError = null;
        return Task.CompletedTask;
    }

    [ReactiveCommand]
    private async Task Save()
    {
        TitleError = string.IsNullOrWhiteSpace(Title)
            ? Localizer.Get(LocaleKeys.Pages_Kanban_Validation_TitleRequired)
            : null;

        if (HasTitleError)
            return;

        await CloseAsync(
            new KanbanTaskModalDraft(
                Title.Trim(),
                Description,
                Priority,
                ParsedTags,
                DueDate
            )
        );
    }

    [ReactiveCommand]
    private async Task Cancel() => await DismissAsync();
}
