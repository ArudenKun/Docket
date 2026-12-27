using System.Collections.ObjectModel;
using System.Globalization;
using Alder.Avalonia.Controls;
using AsyncNavigation;
using Docket.Core.Kanban;
using Docket.Framework;
using Docket.Tasks;
using Docket.ViewModels.Dialogs;
using Docket.Views.Dialogs;
using Jeek.Avalonia.Localization;
using Lucide.Avalonia;
using ReactiveUI.SourceGenerators;

namespace Docket.ViewModels.Pages;

public partial class KanbanPageViewModel : PageViewModel
{
    private readonly IKanbanService _kanbanService;

    public KanbanPageViewModel(IKanbanService kanbanService)
    {
        _kanbanService = kanbanService;
    }

    public override string Name => LocaleKeys.Pages_Kanban_Name;

    public override int Order => 1;

    public override LucideIconKind IconKind { get; protected set; } = LucideIconKind.SquareKanban;

    public ObservableCollection<KanbanLaneViewModel> Lanes { get; } = [];

    [Reactive]
    public partial bool IsEmpty { get; set; } = true;

    public override Task OnNavigatedToAsync(NavigationContext context) =>
        SetBusyAsync(
            LoadBoardCoreAsync,
            Localizer.Get(LocaleKeys.Pages_Kanban_Loading),
            BusyMode.IgnoreIfBusy,
            shouldCatch: false,
            cancellationToken: context.CancellationToken
        );

    [ReactiveCommand]
    private async Task AddLane()
    {
        var dialog = new KanbanLaneDialogViewModel { LazyServiceProvider = LazyServiceProvider };

        if (!await ShowLaneDialogAsync(dialog, Localizer.Get(LocaleKeys.Pages_Kanban_LaneDialog_NewTitle)))
            return;

        dialog.TryGetWipLimit(out var wipLimit);
        var color = NullIfWhiteSpace(dialog.ColorText);
        var request = new CreateLaneRequest(
            dialog.Title.Trim(),
            Color: color,
            WipLimit: wipLimit
        );

        await SetBusyAsync(
            async cancellationToken =>
            {
                await _kanbanService.CreateLaneAsync(request, cancellationToken);
                await LoadBoardCoreAsync(cancellationToken);
            },
            Localizer.Get(LocaleKeys.Pages_Kanban_Saving), showException: false
        );
    }

    [ReactiveCommand]
    private async Task Move(KanbanMoveRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.Item is not KanbanTaskViewModel task)
            return;

        var source = Lanes.FirstOrDefault(lane => Equals(lane.Key, request.SourceColumn));
        var target = Lanes.FirstOrDefault(lane => Equals(lane.Key, request.TargetColumn));
        if (source is null || target is null)
            return;

        var sourceIndex = source.Tasks.IndexOf(task);
        if (sourceIndex < 0)
            return;

        var sameLane = ReferenceEquals(source, target);
        var maximum = target.Tasks.Count - (sameLane ? 1 : 0);
        var insertion = Math.Clamp(request.TargetIndex, 0, Math.Max(0, maximum));

        if (sameLane)
        {
            if (sourceIndex == insertion)
                return;

            source.Tasks.Move(sourceIndex, insertion);
        }
        else
        {
            source.Tasks.RemoveAt(sourceIndex);
            target.Tasks.Insert(insertion, task);
            task.LaneId = target.Id;
        }

        try
        {
            await _kanbanService.MoveTaskAsync(task.Id, target.Id, insertion);
        }
        catch (Exception exception)
        {
            try
            {
                LogException(exception, shouldCatch: true, shouldDisplay: true);
            }
            catch
            {
                // LogException already writes to the logger; the toast host may be unavailable.
            }

            await ReloadBoardSilentlyAsync();
        }
    }

    private async Task AddTaskAsync(KanbanLaneViewModel lane)
    {
        var dialog = new KanbanTaskDialogViewModel
        {
            LazyServiceProvider = LazyServiceProvider,
            Priority = TaskPriority.Medium,
        };

        if (!await ShowTaskDialogAsync(dialog, Localizer.Get(LocaleKeys.Pages_Kanban_TaskDialog_NewTitle)))
            return;

        var request = new CreateTaskRequest(
            dialog.Title.Trim(),
            lane.Id,
            Description: NullIfWhiteSpace(dialog.Description),
            Priority: KanbanTaskViewModel.NormalizePriority(dialog.Priority),
            Tags: dialog.ParsedTags,
            DueDate: ToDueDate(dialog.DueDate)
        );

        await SetBusyAsync(
            async cancellationToken =>
            {
                await _kanbanService.CreateTaskAsync(
                    request,
                    cancellationToken: cancellationToken
                );
                await LoadBoardCoreAsync(cancellationToken);
            },
            Localizer.Get(LocaleKeys.Pages_Kanban_Saving)
        );
    }

    private async Task EditTaskAsync(KanbanTaskViewModel task)
    {
        var dialog = new KanbanTaskDialogViewModel
        {
            LazyServiceProvider = LazyServiceProvider,
            Title = task.Title,
            Description = task.Description ?? string.Empty,
            Priority = task.Priority,
            TagsText = string.Join(", ", task.Tags),
            DueDate = ToDateOnly(task.DueDate),
        };

        if (!await ShowTaskDialogAsync(dialog, Localizer.Get(LocaleKeys.Pages_Kanban_TaskDialog_EditTitle)))
            return;

        var request = new UpdateTaskRequest(
            Title: dialog.Title.Trim(),
            Description: dialog.Description.Trim(),
            Priority: KanbanTaskViewModel.NormalizePriority(dialog.Priority),
            Tags: dialog.ParsedTags,
            DueDate: ToDueDate(dialog.DueDate),
            ClearDueDate: dialog.DueDate is null
        );

        await SetBusyAsync(
            async cancellationToken =>
            {
                await _kanbanService.UpdateTaskAsync(task.Id, request, cancellationToken);
                await LoadBoardCoreAsync(cancellationToken);
            },
            Localizer.Get(LocaleKeys.Pages_Kanban_Saving)
        );
    }

    private async Task DeleteTaskAsync(KanbanTaskViewModel task)
    {
        var result = await MessageBox.ConfirmAsync(
            string.Format(
                CultureInfo.CurrentCulture,
                Localizer.Get(LocaleKeys.Pages_Kanban_DeleteTaskMessage),
                task.Title
            ),
            Localizer.Get(LocaleKeys.Pages_Kanban_DeleteTaskTitle),
            Localizer.Get(LocaleKeys.Pages_Kanban_DeleteConfirm)
        );
        if (result is not DialogResult.OK)
            return;

        await SetBusyAsync(
            async cancellationToken =>
            {
                await _kanbanService.DeleteTaskAsync(task.Id, cancellationToken);
                await LoadBoardCoreAsync(cancellationToken);
            },
            Localizer.Get(LocaleKeys.Pages_Kanban_Saving)
        );
    }

    private async Task EditLaneAsync(KanbanLaneViewModel lane)
    {
        var dialog = new KanbanLaneDialogViewModel
        {
            LazyServiceProvider = LazyServiceProvider,
            Title = lane.Title,
            ColorText = lane.Color ?? string.Empty,
            WipLimitText = lane.WipLimit?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
        };

        if (!await ShowLaneDialogAsync(dialog, Localizer.Get(LocaleKeys.Pages_Kanban_LaneDialog_EditTitle)))
            return;

        dialog.TryGetWipLimit(out var wipLimit);
        var color = dialog.ColorText.Trim();
        var request = new UpdateLaneRequest(
            Title: dialog.Title.Trim(),
            Color: color,
            WipLimit: wipLimit,
            ClearWipLimit: wipLimit is null
        );

        await SetBusyAsync(
            async cancellationToken =>
            {
                await _kanbanService.UpdateLaneAsync(lane.Id, request, cancellationToken);
                await LoadBoardCoreAsync(cancellationToken);
            },
            Localizer.Get(LocaleKeys.Pages_Kanban_Saving)
        );
    }

    private async Task DeleteLaneAsync(KanbanLaneViewModel lane)
    {
        var migrationTarget = Lanes.FirstOrDefault(other => !ReferenceEquals(other, lane));
        var message = lane.Tasks.Count > 0
            ? migrationTarget is not null
                ? string.Format(
                    CultureInfo.CurrentCulture,
                    Localizer.Get(LocaleKeys.Pages_Kanban_DeleteLaneWithTasksMessage),
                    lane.Title,
                    migrationTarget.Title
                )
                : string.Format(
                    CultureInfo.CurrentCulture,
                    Localizer.Get(LocaleKeys.Pages_Kanban_DeleteLaneAndTasksMessage),
                    lane.Title
                )
            : string.Format(
                CultureInfo.CurrentCulture,
                Localizer.Get(LocaleKeys.Pages_Kanban_DeleteLaneMessage),
                lane.Title
            );

        var result = await MessageBox.ConfirmAsync(
            message,
            Localizer.Get(LocaleKeys.Pages_Kanban_DeleteLaneTitle),
            Localizer.Get(LocaleKeys.Pages_Kanban_DeleteConfirm)
        );
        if (result is not DialogResult.OK)
            return;

        await SetBusyAsync(
            async cancellationToken =>
            {
                if (migrationTarget is not null)
                {
                    await _kanbanService.DeleteLaneAsync(
                        lane.Id,
                        migrationTarget.Id,
                        cancellationToken
                    );
                }
                else
                {
                    foreach (var task in lane.Tasks)
                        await _kanbanService.DeleteTaskAsync(task.Id, cancellationToken);

                    await _kanbanService.DeleteLaneAsync(
                        lane.Id,
                        cancellationToken: cancellationToken
                    );
                }

                await LoadBoardCoreAsync(cancellationToken);
            },
            Localizer.Get(LocaleKeys.Pages_Kanban_Saving)
        );
    }

    private async Task<bool> ShowTaskDialogAsync(
        KanbanTaskDialogViewModel dialog,
        string title
    )
    {
        var result = await Dialog.ShowModalAsync<KanbanTaskDialogView>(
            dialog,
            new DialogOptions
            {
                Title = title,
                Size = DialogSize.Large,
                Backdrop = DialogBackdrop.Blur,
                Buttons = DialogButtons.None,
                ShowCloseButton = true,
                CanEscapeDismiss = true,
            }
        );
        return result is DialogResult.OK;
    }

    private async Task<bool> ShowLaneDialogAsync(
        KanbanLaneDialogViewModel dialog,
        string title
    )
    {
        var result = await Dialog.ShowModalAsync<KanbanLaneDialogView>(
            dialog,
            new DialogOptions
            {
                Title = title,
                Size = DialogSize.Medium,
                Backdrop = DialogBackdrop.Blur,
                Buttons = DialogButtons.None,
                ShowCloseButton = true,
                CanEscapeDismiss = true,
            }
        );
        return result is DialogResult.OK;
    }

    private async Task LoadBoardCoreAsync(CancellationToken cancellationToken)
    {
        var board = await _kanbanService.GetBoardAsync(cancellationToken: cancellationToken);
        ApplyBoard(board);
    }

    private async Task ReloadBoardSilentlyAsync()
    {
        try
        {
            await LoadBoardCoreAsync(CancellationToken.None);
        }
        catch (Exception exception)
        {
            LogException(exception, shouldCatch: true, shouldDisplay: false);
        }
    }

    private void ApplyBoard(KanbanBoard board)
    {
        ArgumentNullException.ThrowIfNull(board);

        var lanes = new List<KanbanLaneViewModel>();
        var index = 0;
        foreach (var lane in board.Lanes.OrderBy(lane => lane.Order))
        {
            lanes.Add(
                new KanbanLaneViewModel(
                    lane,
                    index++,
                    AddTaskAsync,
                    EditLaneAsync,
                    DeleteLaneAsync
                )
            );
        }

        var lanesById = lanes.ToDictionary(lane => lane.Id, StringComparer.Ordinal);
        foreach (var task in board.Tasks.OrderBy(task => task.Order))
        {
            if (lanesById.TryGetValue(task.LaneId, out var lane))
            {
                lane.Tasks.Add(
                    new KanbanTaskViewModel(task, EditTaskAsync, DeleteTaskAsync)
                );
            }
        }

        Lanes.Clear();
        foreach (var lane in lanes)
            Lanes.Add(lane);

        IsEmpty = Lanes.Count == 0;
    }

    private static string? NullIfWhiteSpace(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static DateOnly? ToDateOnly(DateTimeOffset? value) =>
        value is { } date ? DateOnly.FromDateTime(date.ToLocalTime().DateTime) : null;

    private static DateTimeOffset? ToDueDate(DateOnly? value) =>
        value is { } date ? new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue)) : null;
}
