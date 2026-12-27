using System.Globalization;
using System.Windows.Input;
using Alder.Avalonia.Controls;
using Docket.Core.Kanban;
using ReactiveUI;
using ReactiveUI.SourceGenerators;

namespace Docket.ViewModels.Pages;

public sealed partial class KanbanTaskViewModel : ReactiveObject
{
    public KanbanTaskViewModel(
        KanbanTask task,
        Func<KanbanTaskViewModel, Task> edit,
        Func<KanbanTaskViewModel, Task> delete
    )
    {
        ArgumentNullException.ThrowIfNull(task);
        ArgumentNullException.ThrowIfNull(edit);
        ArgumentNullException.ThrowIfNull(delete);

        Id = task.Id;
        LaneId = task.LaneId;
        Title = task.Title;
        Description = string.IsNullOrWhiteSpace(task.Description) ? null : task.Description;
        Priority = NormalizePriority(task.Priority);
        Tags = task.Tags;
        DueDate = task.DueDate;
        Order = task.Order;

        EditCommand = ReactiveCommand.CreateFromTask(() => edit(this));
        DeleteCommand = ReactiveCommand.CreateFromTask(() => delete(this));
    }

    public string Id { get; }

    public KanbanTaskViewModel ActionTarget => this;

    [Reactive]
    public partial string LaneId { get; set; }

    public string Title { get; }

    public string? Description { get; }

    public bool HasDescription => Description is not null;

    public string Priority { get; }

    public string PriorityKey => Priority switch
    {
        TaskPriority.Low => LocaleKeys.Pages_Kanban_Priorities_Low,
        TaskPriority.High => LocaleKeys.Pages_Kanban_Priorities_High,
        TaskPriority.Urgent => LocaleKeys.Pages_Kanban_Priorities_Urgent,
        _ => LocaleKeys.Pages_Kanban_Priorities_Medium,
    };

    public AlderStatusColor PriorityColor => Priority switch
    {
        TaskPriority.Low => AlderStatusColor.Success,
        TaskPriority.High => AlderStatusColor.Warning,
        TaskPriority.Urgent => AlderStatusColor.Danger,
        _ => AlderStatusColor.Accent,
    };

    public IReadOnlyList<string> Tags { get; }

    public string TagsText => string.Join(", ", Tags);

    public bool HasTags => Tags.Count > 0;

    public DateTimeOffset? DueDate { get; }

    public bool HasDueDate => DueDate.HasValue;

    public string DueDateText =>
        DueDate is { } dueDate
            ? dueDate.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.CurrentCulture)
            : string.Empty;

    public int Order { get; }

    public ICommand EditCommand { get; }

    public ICommand DeleteCommand { get; }

    public static string NormalizePriority(string? priority) =>
        priority switch
        {
            TaskPriority.Low => TaskPriority.Low,
            TaskPriority.High => TaskPriority.High,
            TaskPriority.Urgent => TaskPriority.Urgent,
            _ => TaskPriority.Medium,
        };
}
