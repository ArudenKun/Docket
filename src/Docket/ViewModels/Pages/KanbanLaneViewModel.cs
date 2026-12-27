using System.Collections.ObjectModel;
using System.Windows.Input;
using Avalonia.Media;
using Docket.Core.Kanban;
using Jeek.Avalonia.Localization;
using ReactiveUI;

namespace Docket.ViewModels.Pages;

public sealed class KanbanLaneViewModel : ReactiveObject
{
    private static readonly string[] FallbackColors =
    [
        "#2E88BD",
        "#D88C25",
        "#30A96E",
        "#8365BD",
        "#BD525C",
    ];

    public KanbanLaneViewModel(
        KanbanLane lane,
        int index,
        Func<KanbanLaneViewModel, Task> addTask,
        Func<KanbanLaneViewModel, Task> editLane,
        Func<KanbanLaneViewModel, Task> deleteLane
    )
    {
        ArgumentNullException.ThrowIfNull(lane);
        ArgumentNullException.ThrowIfNull(addTask);
        ArgumentNullException.ThrowIfNull(editLane);
        ArgumentNullException.ThrowIfNull(deleteLane);

        Id = lane.Id;
        Title = lane.Title;
        Order = lane.Order;
        Color = lane.Color;
        WipLimit = lane.WipLimit;
        IndicatorBrush = CreateIndicatorBrush(lane.Color, index);

        AddCommand = ReactiveCommand.CreateFromTask(() => addTask(this));
        EditLaneCommand = ReactiveCommand.CreateFromTask(() => editLane(this));
        DeleteLaneCommand = ReactiveCommand.CreateFromTask(() => deleteLane(this));
    }

    public string Id { get; }

    public object Key => Id;

    public KanbanLaneViewModel ActionTarget => this;

    public string Title { get; }

    public int Order { get; }

    public string? Color { get; }

    public int? WipLimit { get; }

    public IBrush IndicatorBrush { get; }

    public string AddLabel => Localizer.Get(LocaleKeys.Pages_Kanban_AddTask);

    public string EmptyContent => Localizer.Get(LocaleKeys.Pages_Kanban_NoTasks);

    public ObservableCollection<KanbanTaskViewModel> Tasks { get; } = [];

    public ICommand AddCommand { get; }

    public ICommand EditLaneCommand { get; }

    public ICommand DeleteLaneCommand { get; }

    private static IBrush CreateIndicatorBrush(string? color, int index)
    {
        if (
            !string.IsNullOrWhiteSpace(color)
            && Avalonia.Media.Color.TryParse(color.Trim(), out var parsed)
        )
        {
            return new SolidColorBrush(parsed);
        }

        var fallback = FallbackColors[Math.Abs(index) % FallbackColors.Length];
        return new SolidColorBrush(Avalonia.Media.Color.Parse(fallback));
    }
}
