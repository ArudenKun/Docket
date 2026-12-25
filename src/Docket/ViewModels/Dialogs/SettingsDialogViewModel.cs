using System.Globalization;
using Jeek.Avalonia.Localization;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Disposables;
using ReactiveUI.SourceGenerators;

namespace Docket.ViewModels.Dialogs;

public partial class SettingsDialogViewModel : DialogViewModel
{
    public IReadOnlyList<string> Languages { get; } = Localizer.Languages;

    [Reactive]
    public partial string Language { get; set; }

    public Func<object?, string?> TextSelector =>
        x => x is string key ? CultureInfo.GetCultureInfo(key).DisplayName : null;

    public SettingsDialogViewModel()
    {
        Language = Localizer.Language;
    }

    protected override void Bind(MultipleDisposable disposables)
    {
        this.WhenAnyValue(x => x.Language)
            .Subscribe(value =>
            {
                if (string.IsNullOrWhiteSpace(value) || value == Localizer.Language)
                    return;

                Localizer.Language = value;
            })
            .DisposeWith(disposables);
    }
}
