using System.Windows.Input;
using Alder.Avalonia.Controls;
using Alder.Avalonia.Themes;
using AsyncNavigation;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Styling;
using Avalonia.Themes.Fluent2;
using Docket.Core.Kanban;
using Docket.Framework;
using Docket.Navigation.Regions;
using Docket.ViewModels;
using Docket.ViewModels.Modals;
using Docket.ViewModels.Pages;
using Docket.Views.Modals;
using Docket.Views.Pages;
using Jeek.Avalonia.Localization;
using PocketBase.SDK.Abstractions;
using Volo.Abp.DependencyInjection;

namespace Docket.Tests;

public sealed class KanbanTests
{
    [AvaloniaFact]
    public async Task OnNavigatedToAsync_loads_lanes_and_tasks_in_order()
    {
        EnsureLocalizer();
        var service = new FakeKanbanService
        {
            Board = new KanbanBoard(
                [
                    CreateLane("lane-b", "Doing", order: 1),
                    CreateLane("lane-a", "Todo", order: 0),
                ],
                [
                    CreateTask("task-2", "lane-a", "Second", order: 1),
                    CreateTask("task-3", "lane-b", "Later", order: 0),
                    CreateTask("task-1", "lane-a", "First", order: 0),
                ]
            ),
        };
        using var fixture = new KanbanPageFixture(service);
        var viewModel = fixture.CreateViewModel();

        await viewModel.OnNavigatedToAsync(CreateNavigationContext());

        Assert.Equal(["lane-a", "lane-b"], viewModel.Lanes.Select(lane => lane.Id));
        Assert.Equal(
            ["task-1", "task-2"],
            viewModel.Lanes[0].Tasks.Select(task => task.Id)
        );
        Assert.Equal(["task-3"], viewModel.Lanes[1].Tasks.Select(task => task.Id));
        Assert.False(viewModel.IsEmpty);
        Assert.False(viewModel.LocalTaskRunner.IsBusy);
        Assert.Equal(1, service.GetBoardCalls);
    }

    [AvaloniaFact]
    public async Task OnNavigatedToAsync_marks_an_empty_board()
    {
        EnsureLocalizer();
        var service = new FakeKanbanService();
        using var fixture = new KanbanPageFixture(service);
        var viewModel = fixture.CreateViewModel();

        await viewModel.OnNavigatedToAsync(CreateNavigationContext());

        Assert.Empty(viewModel.Lanes);
        Assert.True(viewModel.IsEmpty);
    }

    [AvaloniaFact]
    public async Task Move_persists_a_cross_lane_move_after_an_optimistic_update()
    {
        EnsureLocalizer();
        var service = new FakeKanbanService
        {
            Board = new KanbanBoard(
                [
                    CreateLane("lane-a", "Todo", order: 0),
                    CreateLane("lane-b", "Doing", order: 1),
                ],
                [
                    CreateTask("task-1", "lane-a", "First", order: 0),
                    CreateTask("task-2", "lane-b", "Second", order: 0),
                ]
            ),
        };
        using var fixture = new KanbanPageFixture(service);
        var viewModel = fixture.CreateViewModel();
        await viewModel.OnNavigatedToAsync(CreateNavigationContext());
        var task = viewModel.Lanes[0].Tasks[0];

        ((ICommand)viewModel.MoveCommand).Execute(
            new KanbanMoveRequest(task, "lane-a", "lane-b", 0, 1)
        );

        Assert.Empty(viewModel.Lanes[0].Tasks);
        Assert.Equal(["task-2", "task-1"], viewModel.Lanes[1].Tasks.Select(item => item.Id));
        Assert.Equal("lane-b", task.LaneId);

        await TestWait.UntilAsync(() => service.Moves.Count == 1, "cross-lane move persisted");
        Assert.Equal(("task-1", "lane-b", 1), service.Moves[0]);
    }

    [AvaloniaFact]
    public async Task Move_reorders_cards_in_the_same_lane()
    {
        EnsureLocalizer();
        var service = new FakeKanbanService
        {
            Board = new KanbanBoard(
                [CreateLane("lane-a", "Todo", order: 0)],
                [
                    CreateTask("task-1", "lane-a", "First", order: 0),
                    CreateTask("task-2", "lane-a", "Second", order: 1),
                    CreateTask("task-3", "lane-a", "Third", order: 2),
                ]
            ),
        };
        using var fixture = new KanbanPageFixture(service);
        var viewModel = fixture.CreateViewModel();
        await viewModel.OnNavigatedToAsync(CreateNavigationContext());
        var task = viewModel.Lanes[0].Tasks[0];

        ((ICommand)viewModel.MoveCommand).Execute(
            new KanbanMoveRequest(task, "lane-a", "lane-a", 0, 2)
        );

        Assert.Equal(["task-2", "task-3", "task-1"], viewModel.Lanes[0].Tasks.Select(item => item.Id));
        await TestWait.UntilAsync(() => service.Moves.Count == 1, "same-lane move persisted");
        Assert.Equal(("task-1", "lane-a", 2), service.Moves[0]);
    }

    [AvaloniaFact]
    public async Task Move_failure_logs_and_reloads_the_board()
    {
        EnsureLocalizer();
        var service = new FakeKanbanService
        {
            Board = new KanbanBoard(
                [
                    CreateLane("lane-a", "Todo", order: 0),
                    CreateLane("lane-b", "Doing", order: 1),
                ],
                [
                    CreateTask("task-1", "lane-a", "First", order: 0),
                    CreateTask("task-2", "lane-a", "Second", order: 1),
                ]
            ),
            MoveException = new InvalidOperationException("move failed"),
        };
        using var fixture = new KanbanPageFixture(service);
        var viewModel = fixture.CreateViewModel();
        await viewModel.OnNavigatedToAsync(CreateNavigationContext());
        var task = viewModel.Lanes[0].Tasks[0];

        ((ICommand)viewModel.MoveCommand).Execute(
            new KanbanMoveRequest(task, "lane-a", "lane-b", 0, 0)
        );

        await TestWait.UntilAsync(
            () => service.GetBoardCalls == 2 && viewModel.Lanes[0].Tasks.Count == 2,
            "board reloaded after move failure"
        );
        Assert.Equal(["task-1", "task-2"], viewModel.Lanes[0].Tasks.Select(item => item.Id));
        Assert.Empty(viewModel.Lanes[1].Tasks);
        Assert.True(fixture.Logs.Contains("move failed"));
    }

    [AvaloniaFact]
    public async Task Task_dialog_validates_and_returns_a_draft()
    {
        EnsureLocalizer();
        using var harness = new ModalTestHarness<KanbanTaskModalViewModel>(
            "kanban-task-dialog-test"
        );
        var showTask = harness.Service.ShowAsync<
            KanbanTaskModalViewModel,
            KanbanTaskModalDraft,
            KanbanTaskModalInput
        >(
            new KanbanTaskModalInput(
                string.Empty,
                string.Empty,
                TaskPriority.Medium,
                string.Empty,
                null
            ),
            new DialogOptions { Title = "New Task" }
        );
        var viewModel = harness.Dialog;

        ((ICommand)viewModel.SaveCommand).Execute(null);

        Assert.True(viewModel.HasTitleError);
        Assert.NotEmpty(viewModel.TitleError!);
        Assert.Equal(0, harness.Presenter.CloseCount);

        viewModel.Title = " Ship release ";
        viewModel.Description = "Cut the build";
        viewModel.Priority = TaskPriority.High;
        viewModel.TagsText = "ui, backend; ui ";
        viewModel.DueDate = new DateOnly(2030, 1, 15);

        ((ICommand)viewModel.SaveCommand).Execute(null);

        var result = await showTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(result.IsCompleted);
        var draft = Assert.IsType<KanbanTaskModalDraft>(result.Value);
        Assert.Equal("Ship release", draft.Title);
        Assert.Equal("Cut the build", draft.Description);
        Assert.Equal(TaskPriority.High, draft.Priority);
        Assert.Equal(["ui", "backend"], draft.Tags);
        Assert.Equal(new DateOnly(2030, 1, 15), draft.DueDate);
        Assert.Equal(1, harness.Presenter.CloseCount);
    }

    [AvaloniaFact]
    public async Task Task_dialog_cancel_dismisses_without_a_result()
    {
        EnsureLocalizer();
        using var harness = new ModalTestHarness<KanbanTaskModalViewModel>(
            "kanban-task-cancel-test"
        );
        var showTask = harness.Service.ShowAsync<
            KanbanTaskModalViewModel,
            KanbanTaskModalDraft,
            KanbanTaskModalInput
        >(
            new KanbanTaskModalInput(
                "Existing",
                string.Empty,
                TaskPriority.High,
                string.Empty,
                null
            )
        );
        var viewModel = harness.Dialog;
        Assert.Equal("Existing", viewModel.Title);
        Assert.Equal(TaskPriority.High, viewModel.Priority);

        ((ICommand)viewModel.CancelCommand).Execute(null);

        var result = await showTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(result.IsCompleted);
        Assert.Null(result.Value);
        Assert.Equal(1, harness.Presenter.CloseCount);
    }

    [AvaloniaFact]
    public async Task Lane_dialog_validates_fields_and_returns_a_draft()
    {
        EnsureLocalizer();
        using var harness = new ModalTestHarness<KanbanLaneModalViewModel>(
            "kanban-lane-dialog-test"
        );
        var showTask = harness.Service.ShowAsync<
            KanbanLaneModalViewModel,
            KanbanLaneModalDraft,
            KanbanLaneModalInput
        >(new KanbanLaneModalInput(string.Empty, "not-a-color"));
        var viewModel = harness.Dialog;

        ((ICommand)viewModel.SaveCommand).Execute(null);

        Assert.True(viewModel.HasTitleError);
        Assert.True(viewModel.HasColorError);
        Assert.Equal(0, harness.Presenter.CloseCount);

        viewModel.Title = " In progress ";
        viewModel.ColorText = "#2E88BD";

        ((ICommand)viewModel.SaveCommand).Execute(null);

        var result = await showTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(result.IsCompleted);
        var draft = Assert.IsType<KanbanLaneModalDraft>(result.Value);
        Assert.Equal("In progress", draft.Title);
        Assert.Equal("#2E88BD", draft.Color);
        Assert.Equal(1, harness.Presenter.CloseCount);
    }

    [AvaloniaFact]
    public async Task Lane_dialog_cancel_dismisses_without_a_result()
    {
        EnsureLocalizer();
        using var harness = new ModalTestHarness<KanbanLaneModalViewModel>(
            "kanban-lane-cancel-test"
        );
        var showTask = harness.Service.ShowAsync<
            KanbanLaneModalViewModel,
            KanbanLaneModalDraft,
            KanbanLaneModalInput
        >(new KanbanLaneModalInput("Doing", string.Empty));
        var viewModel = harness.Dialog;

        ((ICommand)viewModel.CancelCommand).Execute(null);

        var result = await showTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(result.IsCompleted);
        Assert.Equal(1, harness.Presenter.CloseCount);
    }

    [AvaloniaFact]
    public void Kanban_views_load_with_their_view_models()
    {
        EnsureLocalizer();
        var application = Application.Current!;
        var addedStyles = new List<IStyle>();
        if (!application.Styles.OfType<Fluent2Theme>().Any())
        {
            var style = new Fluent2Theme();
            application.Styles.Add(style);
            addedStyles.Add(style);
        }
        if (!application.Styles.OfType<AlderTheme>().Any())
        {
            var style = new AlderTheme();
            application.Styles.Add(style);
            addedStyles.Add(style);
        }

        try
        {
            using var fixture = new KanbanPageFixture(new FakeKanbanService());
            var pageViewModel = fixture.CreateViewModel();
            var page = new KanbanPageView { ViewModel = pageViewModel };

            var pageWindow = ShowInWindow(page);
            Assert.Same(pageViewModel, page.DataContext);
            Assert.Single(page.GetLogicalDescendants().OfType<AlderKanban>());
            CloseWindow(pageWindow);

            var taskDialog = new KanbanTaskModalView
            {
                ViewModel = new KanbanTaskModalViewModel
                {
                    LazyServiceProvider = fixture.Services.LazyServiceProvider,
                },
            };
            var taskWindow = ShowInWindow(taskDialog);
            Assert.IsType<KanbanTaskModalViewModel>(taskDialog.DataContext);
            CloseWindow(taskWindow);

            var laneDialog = new KanbanLaneModalView
            {
                ViewModel = new KanbanLaneModalViewModel
                {
                    LazyServiceProvider = fixture.Services.LazyServiceProvider,
                },
            };
            var laneWindow = ShowInWindow(laneDialog);
            Assert.IsType<KanbanLaneModalViewModel>(laneDialog.DataContext);
            CloseWindow(laneWindow);
        }
        finally
        {
            foreach (var style in addedStyles)
                application.Styles.Remove(style);
        }
    }

    [AvaloniaFact]
    public async Task Add_lane_command_creates_a_lane_from_the_modal_result()
    {
        EnsureLocalizer();
        var service = new FakeKanbanService();
        var modals = new FakeModalService();
        modals.Enqueue(
            ModalResult<KanbanLaneModalDraft>.Completed(new KanbanLaneModalDraft("Todo", "#2E88BD"))
        );
        using var fixture = new KanbanPageFixture(service, modals);
        var viewModel = fixture.CreateViewModel();

        ((ICommand)viewModel.AddLaneCommand).Execute(null);

        await TestWait.UntilAsync(
            () => service.CreatedLanes.Count == 1 && service.GetBoardCalls == 1,
            "lane created"
        );
        var request = Assert.Single(service.CreatedLanes);
        Assert.Equal("Todo", request.Title);
        Assert.Equal("#2E88BD", request.Color);
        var modalRequest = Assert.Single(modals.Requests);
        Assert.Equal(typeof(KanbanLaneModalViewModel), modalRequest.DialogType);
        Assert.Equal(typeof(KanbanLaneModalInput), modalRequest.Parameter!.GetType());
        Assert.NotNull(modalRequest.Options?.Title);
    }

    [AvaloniaFact]
    public async Task Add_task_command_creates_a_task_from_the_modal_result()
    {
        EnsureLocalizer();
        var service = new FakeKanbanService
        {
            Board = new KanbanBoard([CreateLane("lane-a", "Todo", order: 0)], []),
        };
        var modals = new FakeModalService();
        modals.Enqueue(
            ModalResult<KanbanTaskModalDraft>.Completed(
                new KanbanTaskModalDraft(
                    "Ship release",
                    " Cut the build ",
                    TaskPriority.High,
                    ["ui", "backend"],
                    new DateOnly(2030, 1, 15)
                )
            )
        );
        using var fixture = new KanbanPageFixture(service, modals);
        var viewModel = fixture.CreateViewModel();
        await viewModel.OnNavigatedToAsync(CreateNavigationContext());

        ((ICommand)viewModel.Lanes[0].AddCommand).Execute(null);

        await TestWait.UntilAsync(
            () => service.CreatedTasks.Count == 1 && service.GetBoardCalls == 2,
            "task created"
        );
        var request = Assert.Single(service.CreatedTasks);
        Assert.Equal("Ship release", request.Title);
        Assert.Equal("lane-a", request.LaneId);
        Assert.Equal("Cut the build", request.Description);
        Assert.Equal(TaskPriority.High, request.Priority);
        Assert.Equal(["ui", "backend"], request.Tags);
        Assert.Equal(new DateTimeOffset(new DateTime(2030, 1, 15)), request.DueDate);
        var modalRequest = Assert.Single(modals.Requests);
        Assert.Equal(typeof(KanbanTaskModalViewModel), modalRequest.DialogType);
        Assert.Equal(typeof(KanbanTaskModalInput), modalRequest.Parameter!.GetType());
    }

    [AvaloniaFact]
    public async Task Edit_task_command_updates_a_task_from_the_modal_result()
    {
        EnsureLocalizer();
        var service = new FakeKanbanService
        {
            Board = new KanbanBoard(
                [CreateLane("lane-a", "Todo", order: 0)],
                [CreateTask("task-1", "lane-a", "Old", order: 0)]
            ),
        };
        var modals = new FakeModalService();
        modals.Enqueue(
            ModalResult<KanbanTaskModalDraft>.Completed(
                new KanbanTaskModalDraft("New", " Details ", TaskPriority.Low, [], null)
            )
        );
        using var fixture = new KanbanPageFixture(service, modals);
        var viewModel = fixture.CreateViewModel();
        await viewModel.OnNavigatedToAsync(CreateNavigationContext());

        ((ICommand)viewModel.Lanes[0].Tasks[0].EditCommand).Execute(null);

        await TestWait.UntilAsync(
            () => service.UpdatedTasks.Count == 1 && service.GetBoardCalls == 2,
            "task updated"
        );
        var request = Assert.Single(service.UpdatedTasks).Request;
        Assert.Equal("New", request.Title);
        Assert.Equal("Details", request.Description);
        Assert.Equal(TaskPriority.Low, request.Priority);
        Assert.True(request.ClearDueDate);
        var input = Assert.IsType<KanbanTaskModalInput>(
            Assert.Single(modals.Requests).Parameter
        );
        Assert.Equal("Old", input.Title);
    }

    [AvaloniaFact]
    public async Task Edit_lane_command_updates_a_lane_from_the_modal_result()
    {
        EnsureLocalizer();
        var service = new FakeKanbanService
        {
            Board = new KanbanBoard(
                [CreateLane("lane-a", "Todo", order: 0)],
                []
            ),
        };
        var modals = new FakeModalService();
        modals.Enqueue(
            ModalResult<KanbanLaneModalDraft>.Completed(
                new KanbanLaneModalDraft("Doing", string.Empty)
            )
        );
        using var fixture = new KanbanPageFixture(service, modals);
        var viewModel = fixture.CreateViewModel();
        await viewModel.OnNavigatedToAsync(CreateNavigationContext());

        ((ICommand)viewModel.Lanes[0].EditLaneCommand).Execute(null);

        await TestWait.UntilAsync(
            () => service.UpdatedLanes.Count == 1 && service.GetBoardCalls == 2,
            "lane updated"
        );
        var request = Assert.Single(service.UpdatedLanes);
        Assert.Equal("Doing", request.Title);
        Assert.Equal(string.Empty, request.Color);
        var input = Assert.IsType<KanbanLaneModalInput>(
            Assert.Single(modals.Requests).Parameter
        );
        Assert.Equal("Todo", input.Title);
    }

    private static NavigationContext CreateNavigationContext() =>
        new()
        {
            RegionName = RegionId.MainWindow.Value,
            ViewName = typeof(KanbanPageView).GetViewId().Value,
        };

    private static Window ShowInWindow(Control content)
    {
        var window = new Window { Width = 1200, Height = 800, Content = content };
        window.Show();
        TestWait.Pump();
        return window;
    }

    private static void CloseWindow(Window window)
    {
        window.Close();
        TestWait.Pump();
    }

    private static KanbanLane CreateLane(string id, string title, int order) =>
        new()
        {
            Id = id,
            Title = title,
            Order = order,
        };

    private static KanbanTask CreateTask(string id, string laneId, string title, int order) =>
        new()
        {
            Id = id,
            LaneId = laneId,
            Title = title,
            Order = order,
        };

    private static void EnsureLocalizer()
    {
        var localizationDirectory = Path.GetDirectoryName(
            FindLocalizationFile("en.json")
        )!;
        var languages = new Dictionary<string, Func<Stream>>
        {
            ["en"] = () => OpenRead(Path.Combine(localizationDirectory, "en.json")),
            ["es"] = () => OpenRead(Path.Combine(localizationDirectory, "es.json")),
        };
        Localizer.SetLocalizer(new JsonLocalizer(languages) { FallbackLanguage = "en" });
        Localizer.Language = "en";
    }

    private static Stream OpenRead(string path) =>
        new MemoryStream(File.ReadAllBytes(path), writable: false);

    private static string FindLocalizationFile(string fileName)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(
                directory.FullName,
                "src",
                "Docket",
                "Assets",
                "Localization",
                fileName
            );
            if (File.Exists(candidate))
                return candidate;

            directory = directory.Parent;
        }

        throw new FileNotFoundException(
            $"Could not locate localization file '{fileName}' from '{AppContext.BaseDirectory}'."
        );
    }

    private sealed class KanbanPageFixture : IDisposable
    {
        private readonly TestLogCollector _logs = new();
        private readonly TestServices _services;

        public KanbanPageFixture(FakeKanbanService service, FakeModalService? modals = null)
        {
            Service = service;
            Modals = modals ?? new FakeModalService();
            var (manager, _) = RegionManagerFactory.Create();
            _services = new TestServices(manager, _logs);
        }

        public FakeKanbanService Service { get; }

        public FakeModalService Modals { get; }

        public TestLogCollector Logs => _logs;

        public TestServices Services => _services;

        public KanbanPageViewModel CreateViewModel() =>
            new(Service, Modals) { LazyServiceProvider = _services.LazyServiceProvider };

        public void Dispose() => _services.Dispose();
    }

    private sealed record FakeModalRequest(
        Type DialogType,
        object? Parameter,
        DialogOptions? Options
    );

    private sealed class FakeModalService : IModalService
    {
        private readonly Queue<Func<object?>> _responses = new();

        public List<FakeModalRequest> Requests { get; } = [];

        public void Enqueue<TResult>(ModalResult<TResult> result) =>
            _responses.Enqueue(() => result);

        public Task<ModalResult<TResult>> ShowAsync<TDialog, TResult>(
            DialogOptions? options = null,
            CancellationToken cancellationToken = default
        )
            where TDialog : ModalViewModel<TResult>
        {
            Requests.Add(new FakeModalRequest(typeof(TDialog), null, options));
            return Task.FromResult(Dequeue<TResult>());
        }

        public Task<ModalResult<TResult>> ShowAsync<TDialog, TResult, TParameter>(
            TParameter parameter,
            DialogOptions? options = null,
            CancellationToken cancellationToken = default
        )
            where TDialog : ModalViewModel<TResult>, IModalParameter<TParameter>
            where TParameter : notnull
        {
            Requests.Add(new FakeModalRequest(typeof(TDialog), parameter, options));
            return Task.FromResult(Dequeue<TResult>());
        }

        public Task ShowAsync<TDialog>(
            DialogOptions? options = null,
            CancellationToken cancellationToken = default
        )
            where TDialog : ModalViewModel
        {
            Requests.Add(new FakeModalRequest(typeof(TDialog), null, options));
            return Task.CompletedTask;
        }

        public Task<bool> CloseAsync<TResult>(
            ModalViewModel<TResult> dialog,
            TResult result
        ) => Task.FromResult(true);

        public Task<bool> CloseAsync(ModalViewModel dialog) => Task.FromResult(true);

        public Task<bool> DismissAsync(ModalViewModel dialog) => Task.FromResult(true);

        private ModalResult<TResult> Dequeue<TResult>()
        {
            if (_responses.Count == 0)
                return ModalResult<TResult>.Dismissed;

            var next = _responses.Dequeue()();
            return next is ModalResult<TResult> result
                ? result
                : ModalResult<TResult>.Dismissed;
        }
    }

    private sealed class FakeKanbanService : IKanbanService
    {
        public KanbanBoard Board { get; set; } = new([], []);

        public int GetBoardCalls { get; private set; }

        public Exception? MoveException { get; set; }

        public List<(string TaskId, string TargetLaneId, int NewOrder)> Moves { get; } = [];

        public List<CreateLaneRequest> CreatedLanes { get; } = [];

        public List<UpdateLaneRequest> UpdatedLanes { get; } = [];

        public List<CreateTaskRequest> CreatedTasks { get; } = [];

        public List<(string TaskId, UpdateTaskRequest Request)> UpdatedTasks { get; } = [];

        public Task<KanbanBoard> GetBoardAsync(
            KanbanTaskQuery? query = null,
            CancellationToken cancellationToken = default
        )
        {
            GetBoardCalls++;
            return Task.FromResult(Board);
        }

        public Task<KanbanTask> MoveTaskAsync(
            string taskId,
            string targetLaneId,
            int newOrder,
            CancellationToken cancellationToken = default
        )
        {
            Moves.Add((taskId, targetLaneId, newOrder));
            if (MoveException is { } exception)
                return Task.FromException<KanbanTask>(exception);

            return Task.FromResult(
                Board.Tasks.FirstOrDefault(task => task.Id == taskId)
                    ?? new KanbanTask { Id = taskId, LaneId = targetLaneId, Order = newOrder }
            );
        }

        public Task<List<KanbanLane>> GetLanesAsync(
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();

        public Task<KanbanLane> GetLaneAsync(
            string laneId,
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();

        public Task<KanbanLane> CreateLaneAsync(
            CreateLaneRequest request,
            CancellationToken cancellationToken = default
        )
        {
            CreatedLanes.Add(request);
            return Task.FromResult(
                new KanbanLane
                {
                    Id = "new-lane",
                    Title = request.Title,
                    Color = request.Color,
                    Order = 0,
                }
            );
        }

        public Task<KanbanLane> UpdateLaneAsync(
            string laneId,
            UpdateLaneRequest request,
            CancellationToken cancellationToken = default
        )
        {
            UpdatedLanes.Add(request);
            return Task.FromResult(
                Board.Lanes.FirstOrDefault(lane => lane.Id == laneId)
                    ?? new KanbanLane { Id = laneId, Title = request.Title ?? string.Empty }
            );
        }

        public Task ReorderLanesAsync(
            IReadOnlyList<string> orderedLaneIds,
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();

        public Task DeleteLaneAsync(
            string laneId,
            string? moveTasksToLaneId = null,
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();

        public Task<List<KanbanTask>> GetTasksAsync(
            KanbanTaskQuery? query = null,
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();

        public Task<KanbanTask> GetTaskAsync(
            string taskId,
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();

        public Task<KanbanTask> CreateTaskAsync(
            CreateTaskRequest request,
            IReadOnlyList<FileUpload>? attachments = null,
            CancellationToken cancellationToken = default
        )
        {
            CreatedTasks.Add(request);
            return Task.FromResult(
                new KanbanTask
                {
                    Id = "new-task",
                    LaneId = request.LaneId,
                    Title = request.Title,
                }
            );
        }

        public Task<KanbanTask> UpdateTaskAsync(
            string taskId,
            UpdateTaskRequest request,
            CancellationToken cancellationToken = default
        )
        {
            UpdatedTasks.Add((taskId, request));
            return Task.FromResult(
                Board.Tasks.FirstOrDefault(task => task.Id == taskId)
                    ?? new KanbanTask { Id = taskId, Title = request.Title ?? string.Empty }
            );
        }

        public Task DeleteTaskAsync(
            string taskId,
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();

        public Task<KanbanTask> UploadTaskAttachmentsAsync(
            string taskId,
            IReadOnlyList<FileUpload> attachments,
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();

        public Task<KanbanTask> ReplaceTaskAttachmentsAsync(
            string taskId,
            IReadOnlyList<FileUpload> attachments,
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();

        public Task<KanbanTask> RemoveTaskAttachmentsAsync(
            string taskId,
            IReadOnlyList<string> fileNames,
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();

        public Task<string> GetAttachmentUrlAsync(
            string taskId,
            string fileName,
            string? thumb = null,
            bool useProtectedToken = false,
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();

        public string GetAttachmentUrl(
            RecordModel record,
            string fileName,
            string? thumb = null,
            string? token = null
        ) => throw new NotSupportedException();

        public Task<UnsubscribeFunc> SubscribeToLanesAsync(
            Action<string, RecordModel?> handler,
            string recordId = "*",
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();

        public Task<UnsubscribeFunc> SubscribeToTasksAsync(
            Action<string, RecordModel?> handler,
            string recordId = "*",
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();
    }
}
