using System.Collections.ObjectModel;
using Humanizer;
using Jeek.Avalonia.Localization;
using Lucide.Avalonia;
using ReactiveUI;
using ReactiveUI.SourceGenerators;

namespace Docket.ViewModels.Pages;

public abstract partial class PageViewModel : NavigationViewModel
{
    /// <summary>1
    /// The Order of the page.
    /// </summary>
    public virtual int Order => int.MaxValue;

    /// <summary>
    /// The display name of the page.
    /// </summary>
    public virtual string Name =>
        GetType().Name.Replace("PageViewModel", string.Empty).Humanize(LetterCasing.Title);

    /// <summary>
    /// Is the Page in the footer
    /// </summary>
    public virtual bool IsFooter { get; protected set; }

    /// <summary>
    /// Is the Page Visible
    /// </summary>
    [Reactive]
    public virtual partial bool IsVisible { get; set; } = true;

    /// <summary>
    /// The icon of the page.
    /// </summary>
    public virtual LucideIconKind IconKind { get; protected set; } = LucideIconKind.House;

    public virtual PageViewModel? Parent { get; protected set; }
    public virtual ObservableCollection<PageViewModel> Children { get; protected set; } = [];

    [Reactive]
    public partial bool IsExpanded { get; set; }

    public void RefreshName()
    {
        this.RaisePropertyChanged(nameof(Name));
    }
}
