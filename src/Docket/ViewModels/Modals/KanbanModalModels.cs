namespace Docket.ViewModels.Modals;

public sealed record KanbanTaskModalInput(
    string Title,
    string Description,
    string Priority,
    string TagsText,
    DateOnly? DueDate
);

public sealed record KanbanTaskModalDraft(
    string Title,
    string Description,
    string Priority,
    IReadOnlyList<string> Tags,
    DateOnly? DueDate
);

public sealed record KanbanLaneModalInput(string Title, string ColorText);

public sealed record KanbanLaneModalDraft(string Title, string Color);
