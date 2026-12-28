using System.Collections.ObjectModel;
using System.Windows.Input;
using Alder.Avalonia.Controls;
using AsyncAwaitBestPractices;
using AsyncNavigation;
using Avalonia.Styling;
using Docket.Authentication;
using Docket.Framework;
using Docket.Navigation;
using Docket.Navigation.Regions;
using Docket.Settings;
using Docket.ViewModels.Modals;
using Docket.ViewModels.Pages;
using Jeek.Avalonia.Localization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ReactiveUI;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Disposables;
using ReactiveUI.SourceGenerators;

namespace Docket.ViewModels;

public partial class MainViewModel : NavigationViewModel
{
    private readonly IReadOnlyList<PageViewModel> _allPages;
    private readonly AuthService _authService;
    private readonly ThemeService _themeService;
    private PageViewModel? _selectedPage;
    private bool _isInitialized;
    private bool _isInitializing;

    public MainViewModel(
        IEnumerable<PageViewModel> pages,
        AuthService authService,
        ThemeService themeService
    )
    {
        _allPages = [.. pages];
        _authService = authService;
        _themeService = themeService;
    }

    public IReadOnlyList<PageViewModel> Pages
    {
        get;
        private set
        {
            field = value;
            this.RaisePropertyChanged();
        }
    } = [];

    public IReadOnlyList<PageViewModel> FooterPages
    {
        get;
        private set
        {
            field = value;
            this.RaisePropertyChanged();
        }
    } = [];

    [Reactive]
    public partial bool IsSideBarOpen { get; set; } = true;

    public string SearchPlaceholder => LocaleKeys.SideBarTemplate_SearchPlaceholder;

    public PageViewModel? SelectedPage
    {
        get => _selectedPage;
        set
        {
            if (_isInitializing)
                return;

            SetSelectedPage(value, navigate: true);
        }
    }

    public AlderUserThemeMode ThemeMode
    {
        get => _themeService.ThemeMode;
        set => _themeService.SetThemeMode(value);
    }

    public ThemeVariant PreviewTheme => ThemeMode.ToThemeVariant();

    #region Account

    [Reactive]
    public partial string AccountName { get; set; } = string.Empty;

    [Reactive]
    public partial string AccountEmail { get; set; } = string.Empty;

    [Reactive]
    public partial string AccountAvatar { get; set; } = string.Empty;

    public ObservableCollection<BindingAction> AccountActions { get; } = [];

    #endregion

    protected override void Bind(MultipleDisposable disposables)
    {
        _themeService.Subscribe(OnThemeModeChanged).DisposeWith(disposables);
    }

    private void OnThemeModeChanged(AlderUserThemeMode _)
    {
        this.RaisePropertyChanged(nameof(ThemeMode));
        this.RaisePropertyChanged(nameof(PreviewTheme));
    }

    public override async Task OnNavigatedToAsync(NavigationContext context)
    {
        EnsureInitialized();

        if (SelectedPage is { } page)
            await NavigateToPageAsync(page, context.CancellationToken);
    }

    private void EnsureInitialized()
    {
        if (_isInitialized)
            return;

        _isInitialized = true;
        _isInitializing = true;

        try
        {
            var visiblePages = _allPages.Where(page => page.IsVisible).ToArray();

            PageViewModel[] pages =
            [
                .. visiblePages.Where(page => !page.IsFooter).OrderBy(x => x.Order),
            ];
            PageViewModel[] footerPages =
            [
                .. visiblePages.Where(page => page.IsFooter).OrderBy(x => x.Order),
            ];

            if (_authService.GetCurrentSession() is { } session)
            {
                AccountName =
                    session.Kind == AuthPrincipalKind.SuperUser
                        ? $"{session.Email} (SuperUser)"
                        : session.Name;
                AccountEmail = session.Email;
                AccountAvatar = session.AvatarUrl;
            }

            AccountActions.Add(
                new BindingAction(
                    LocaleKeys.Pages_Home_AccountMenu_Settings,
                    ReactiveCommand.CreateFromTask(OpenSettingsAsync)
                )
            );

            Pages = pages;
            FooterPages = footerPages;
            SetSelectedPage(pages.FirstOrDefault(), navigate: false);
        }
        finally
        {
            _isInitializing = false;
        }
    }

    private async Task OpenSettingsAsync()
    {
        var modalService = LazyServiceProvider.GetRequiredService<IModalService>();
        await modalService.ShowAsync<SettingsModalViewModel>(
            new DialogOptions
            {
                Size = DialogSize.Cover,
                Backdrop = DialogBackdrop.Blur,
                ShowCloseButton = true,
                CanEscapeDismiss = true,
            }
        );
    }

    private void SetSelectedPage(PageViewModel? value, bool navigate)
    {
        if (ReferenceEquals(_selectedPage, value))
            return;

        _selectedPage = value;
        this.RaisePropertyChanged(nameof(SelectedPage));

        if (navigate && value is not null)
        {
            NavigateToPageAsync(value)
                .SafeFireAndForget(exception =>
                    Logger.LogError(exception, "Failed to navigate to page {Page}", value.Name)
                );
        }
    }

    [ReactiveCommand]
    private async Task Logout()
    {
        var result = await MessageBox.ConfirmAsync(
            Localizer.Get(LocaleKeys.Dialogs_Logout_Message),
            Localizer.Get(LocaleKeys.Dialogs_Logout_Title),
            Localizer.Get(LocaleKeys.Dialogs_Logout_Confirm)
        );
        if (result is not DialogResult.OK)
            return;

        _authService.SignOut();
    }

    private async Task NavigateToPageAsync(
        PageViewModel page,
        CancellationToken cancellationToken = default
    )
    {
        if (!RegionManager.TryGetRegion(RegionId.Main.Value, out _))
            return;

        if (!PageViewRegistry.TryGetViewId(page, out var viewId))
        {
            Logger.LogWarning(
                "No view is registered for page type {PageType}",
                page.GetType().FullName
            );
            return;
        }

        if (RegionManager.GetCurrentViewId(RegionId.Main) == viewId)
            return;

        var result = await RegionManager.RequestNavigateAsync(
            RegionId.Main,
            viewId,
            cancellationToken: cancellationToken
        );

        if (!result.IsSuccessful)
        {
            Logger.LogWarning(
                "Navigation to page {Page} did not succeed: {Status}",
                page.Name,
                result.Status
            );
        }
    }

    public sealed class BindingAction(string title, ICommand command)
    {
        public string Title { get; } = title;
        public ICommand Command { get; } = command;
    }
}
