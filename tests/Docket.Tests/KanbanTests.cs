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
using Docket.ViewModels;
using Docket.ViewModels.Dialogs;
using Docket.ViewModels.Pages;
using Docket.Views.Dialogs;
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

        await viewModel.OnNavigatedToAsync(new NavigationContext());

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

        await viewModel.OnNavigatedToAsync(new NavigationContext());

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
        await viewModel.OnNavigatedToAsync(new NavigationContext());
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
        await viewModel.OnNavigatedToAsync(new NavigationContext());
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
        await viewModel.OnNavigatedToAsync(new NavigationContext());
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

    [Fact]
    public void Task_dialog_validates_title_and_requests_close()
    {
        EnsureLocalizer();
        using var fixture = new KanbanPageFixture(new FakeKanbanService());
        var viewModel = new KanbanTaskDialogViewModel
        {
            LazyServiceProvider = fixture.Services.LazyServiceProvider,
        };
        var results = new List<DialogResult>();
        viewModel.RequestClose += (_, result) => results.Add(result);

        ((ICommand)viewModel.SaveCommand).Execute(null);

        Assert.True(viewModel.HasTitleError);
        Assert.NotEmpty(viewModel.TitleError!);
        Assert.Empty(results);

        viewModel.Title = " Ship release ";
        viewModel.Description = "Cut the build";
        viewModel.Priority = TaskPriority.High;
        viewModel.TagsText = "ui, backend; ui ";
        viewModel.DueDate = new DateOnly(2030, 1, 15);

        ((ICommand)viewModel.SaveCommand).Execute(null);

        Assert.False(viewModel.HasTitleError);
        Assert.Equal([DialogResult.OK], results);
        Assert.Equal(["ui", "backend"], viewModel.ParsedTags);

        ((ICommand)viewModel.CancelCommand).Execute(null);

        Assert.Equal([DialogResult.OK, DialogResult.Cancel], results);
    }

    [Fact]
    public void Lane_dialog_validates_fields_and_parses_wip_limit()
    {
        EnsureLocalizer();
        using var fixture = new KanbanPageFixture(new FakeKanbanService());
        var viewModel = new KanbanLaneDialogViewModel
        {
            LazyServiceProvider = fixture.Services.LazyServiceProvider,
            ColorText = "not-a-color",
            WipLimitText = "0",
        };
        var results = new List<DialogResult>();
        viewModel.RequestClose += (_, result) => results.Add(result);

        ((ICommand)viewModel.SaveCommand).Execute(null);

        Assert.True(viewModel.HasTitleError);
        Assert.True(viewModel.HasColorError);
        Assert.True(viewModel.HasWipLimitError);
        Assert.Empty(results);

        viewModel.Title = " In progress ";
        viewModel.ColorText = "#2E88BD";
        viewModel.WipLimitText = "5";

        ((ICommand)viewModel.SaveCommand).Execute(null);

        Assert.False(viewModel.HasTitleError);
        Assert.False(viewModel.HasColorError);
        Assert.False(viewModel.HasWipLimitError);
        Assert.Equal([DialogResult.OK], results);
        Assert.True(viewModel.TryGetWipLimit(out var wipLimit));
        Assert.Equal(5, wipLimit);

        viewModel.WipLimitText = " ";
        Assert.True(viewModel.TryGetWipLimit(out var unlimited));
        Assert.Null(unlimited);

        ((ICommand)viewModel.CancelCommand).Execute(null);
        Assert.Equal([DialogResult.OK, DialogResult.Cancel], results);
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

            var taskDialog = new KanbanTaskDialogView
            {
                ViewModel = new KanbanTaskDialogViewModel
                {
                    LazyServiceProvider = fixture.Services.LazyServiceProvider,
                },
            };
            var taskWindow = ShowInWindow(taskDialog);
            Assert.IsType<KanbanTaskDialogViewModel>(taskDialog.DataContext);
            CloseWindow(taskWindow);

            var laneDialog = new KanbanLaneDialogView
            {
                ViewModel = new KanbanLaneDialogViewModel
                {
                    LazyServiceProvider = fixture.Services.LazyServiceProvider,
                },
            };
            var laneWindow = ShowInWindow(laneDialog);
            Assert.IsType<KanbanLaneDialogViewModel>(laneDialog.DataContext);
            CloseWindow(laneWindow);
        }
        finally
        {
            foreach (var style in addedStyles)
                application.Styles.Remove(style);
        }
    }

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

        public KanbanPageFixture(FakeKanbanService service)
        {
            Service = service;
            var (manager, _) = RegionManagerFactory.Create();
            _services = new TestServices(manager, _logs);
        }

        public FakeKanbanService Service { get; }

        public TestLogCollector Logs => _logs;

        public TestServices Services => _services;

        public KanbanPageViewModel CreateViewModel() =>
            new(Service) { LazyServiceProvider = _services.LazyServiceProvider };

        public void Dispose() => _services.Dispose();
    }

    private sealed class FakeKanbanService : IKanbanService
    {
        public KanbanBoard Board { get; set; } = new([], []);

        public int GetBoardCalls { get; private set; }

        public Exception? MoveException { get; set; }

        public List<(string TaskId, string TargetLaneId, int NewOrder)> Moves { get; } = [];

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
        ) => throw new NotSupportedException();

        public Task<KanbanLane> UpdateLaneAsync(
            string laneId,
            UpdateLaneRequest request,
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();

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
        ) => throw new NotSupportedException();

        public Task<KanbanTask> UpdateTaskAsync(
            string taskId,
            UpdateTaskRequest request,
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();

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
