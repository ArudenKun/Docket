using FluentBuilder;

namespace Docket.Navigation.Indicators;

[AutoGenerateBuilder(FluentBuilderMethods.WithOnly)]
public sealed record InnerIndicatorOptions
{
    public string Title { get; init; } = "Loading";
    public string? Text { get; init; }
    public bool Cancel { get; init; }

    public InnerIndicatorOptions() { }

    public InnerIndicatorOptions(string title)
        : this(title, null, false) { }

    public InnerIndicatorOptions(bool cancel)
        : this("Loading", null, cancel) { }

    public InnerIndicatorOptions(string title, string? text)
        : this(title, text, false) { }

    public InnerIndicatorOptions(string title, bool cancel)
        : this(title, null, cancel) { }

    public InnerIndicatorOptions(string title, string? text, bool cancel)
    {
        Title = title;
        Text = text;
        Cancel = cancel;
    }

    public static InnerIndicatorOptionsBuilder Create() => new();
}
