using System.Collections.ObjectModel;
using System.Windows.Input;
using Alder.Avalonia.Controls;
using AsyncAwaitBestPractices;
using AsyncNavigation;
using Avalonia;
using Avalonia.Styling;
using Configuration.Writable;
using Docket.Core.PocketBase.Models;
using Docket.Framework;
using Docket.Navigation;
using Docket.Navigation.Regions;
using Docket.Settings;
using Docket.ViewModels.Pages;
using Docket.Views.Dialogs;
using Jeek.Avalonia.Localization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PocketBase.SDK.Abstractions;
using ReactiveUI;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Disposables;
using ReactiveUI.Primitives.Extensions;
using ReactiveUI.SourceGenerators;

namespace Docket.ViewModels;

public partial class MainViewModel : NavigationViewModel
{
    private readonly IReadOnlyList<PageViewModel> _allPages;
    private readonly IPocketBaseClient _pocketBaseClient;
    private PageViewModel? _selectedPage;
    private bool _isInitialized;
    private bool _isInitializing;

    public MainViewModel(IEnumerable<PageViewModel> pages, IPocketBaseClient pocketBaseClient)
    {
        _allPages = [.. pages];
        _pocketBaseClient = pocketBaseClient;
    }

    protected IWritableOptions<AppSettings> AppSettingsOptions =>
        LazyServiceProvider.GetRequiredService<IWritableOptions<AppSettings>>();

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
        get;
        set
        {
            if (field == value)
                return;

            this.RaiseAndSetIfChanged(ref field, value);
            this.RaisePropertyChanged(nameof(PreviewTheme));
            ApplyThemeMode(value);
        }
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
        ThemeMode = AppSettingsOptions.CurrentValue.ThemeMode;
        ApplyThemeMode(ThemeMode);

        this.WhenAnyValue(x => x.ThemeMode)
            .SubscribeAsync(async mode =>
            {
                if (mode == AppSettingsOptions.CurrentValue.ThemeMode)
                    return;

                await AppSettingsOptions.SaveAsync(settings => settings.ThemeMode = mode);
            })
            .DisposeWith(disposables);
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

            if (_pocketBaseClient.AuthStore.Record is { } record)
            {
                var user = record.ToModel<PocketBaseUser>();
                AccountName = _pocketBaseClient.AuthStore.IsSuperuser
                    ? $"SuperUser ({user.Email})"
                    : user.Name;
                AccountEmail = user.Email;
                AccountAvatar = _pocketBaseClient.Files.GetURL(user.Record!, user.Avatar);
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
        await Dialog.ShowViewAsync<SettingsDialogView>(
            new DialogOptions
            {
                Size = DialogSize.Cover,
                Backdrop = DialogBackdrop.Blur,
                ShowCloseButton = true,
                CanEscapeDismiss = true,
            }
        );

        ThemeMode = AppSettingsOptions.CurrentValue.ThemeMode;
        ApplyThemeMode(ThemeMode);
    }

    private static void ApplyThemeMode(AlderUserThemeMode mode)
    {
        if (Application.Current is { } application)
            application.RequestedThemeVariant = mode.ToThemeVariant();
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

        var authStore = _pocketBaseClient.AuthStore;
        if (authStore.IsValid || authStore.Record is not null)
        {
            authStore.Clear();
        }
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
