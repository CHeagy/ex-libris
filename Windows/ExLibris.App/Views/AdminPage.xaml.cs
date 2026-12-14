using ExLibris.App.Helpers;
using ExLibris.App.Services;
using ExLibris.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Windows.System;

namespace ExLibris.App.Views;

public sealed partial class AdminPage : Page
{
    public AdminViewModel ViewModel { get; } = new();

    private bool _usersLoaded, _sessionsLoaded, _backupsLoaded;

    public AdminPage()
    {
        InitializeComponent();
        NavigationCacheMode = NavigationCacheMode.Required;
        UserChoice.SelectedIndex = 0;
        Loaded += (_, _) =>
        {
            var start = StartSection;
            StartSection = null;
            if (start is null && Sections.SelectedItem is not null) return;
            Sections.SelectedItem = Sections.Items.FirstOrDefault(i => (string)i.Tag == start) ?? LibrariesTab;
        };
    }

    public static string? StartSection { get; set; }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ViewModel.ShowLibraries();
    }

    private string Section => (string?)Sections.SelectedItem?.Tag ?? "libraries";

    private void OnSectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        var section = Section;
        LibrariesPane.Visibility = section == "libraries" ? Visibility.Visible : Visibility.Collapsed;
        UsersPane.Visibility = section == "users" ? Visibility.Visible : Visibility.Collapsed;
        SessionsPane.Visibility = section == "sessions" ? Visibility.Visible : Visibility.Collapsed;
        BackupsPane.Visibility = section == "backups" ? Visibility.Visible : Visibility.Collapsed;
        switch (section)
        {
            case "users" when !_usersLoaded:
                _usersLoaded = true;
                _ = ViewModel.LoadUsersAsync();
                break;
            case "sessions" when !_sessionsLoaded:
                _sessionsLoaded = true;
                if (!_usersLoaded)
                {
                    _usersLoaded = true;
                    _ = ViewModel.LoadUsersAsync();
                }
                _ = ViewModel.LoadSessionsAsync(SelectedUserId);
                break;
            case "backups" when !_backupsLoaded:
                _backupsLoaded = true;
                _ = ViewModel.LoadBackupsAsync();
                break;
        }
    }

    private void OnErrorClosed(InfoBar sender, InfoBarClosedEventArgs args) => ViewModel.Error = null;

    private void OnScan(SplitButton sender, SplitButtonClickEventArgs args)
    {
        if (Clicked.Item<AdminLibraryRow>(sender) is { } row) _ = ViewModel.ScanAsync(row, force: false);
    }

    private void OnForceScan(object sender, RoutedEventArgs e)
    {
        if (Clicked.Item<AdminLibraryRow>(sender) is { } row) _ = ViewModel.ScanAsync(row, force: true);
    }

    private async void OnAddUser(object sender, RoutedEventArgs e)
    {
        if (await UserEditor.ShowAsync(XamlRoot, null)) await ViewModel.LoadUsersAsync();
    }

    private void OnRefreshUsers(object sender, RoutedEventArgs e) => _ = ViewModel.LoadUsersAsync();

    private async void OnUserClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is AdminUserRow row && await UserEditor.ShowAsync(XamlRoot, row.User)) await ViewModel.LoadUsersAsync();
    }

    private void OnUserContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if ((args.OriginalSource as FrameworkElement)?.DataContext is not AdminUserRow row) return;
        args.Handled = true;
        var menu = new MenuFlyout();
        var edit = new MenuFlyoutItem { Text = "Edit…", Icon = new SymbolIcon(Symbol.Edit) };
        edit.Click += async (_, _) =>
        {
            if (await UserEditor.ShowAsync(XamlRoot, row.User)) await ViewModel.LoadUsersAsync();
        };
        menu.Items.Add(edit);
        if (!row.User.IsRoot && !row.IsSelf)
        {
            var delete = new MenuFlyoutItem { Text = "Delete User…", Icon = new SymbolIcon(Symbol.Delete) };
            delete.Click += async (_, _) =>
            {
                if (await UserEditor.DeleteAsync(XamlRoot, row.User)) await ViewModel.LoadUsersAsync();
            };
            menu.Items.Add(delete);
        }
        ShowMenu(menu, sender, args);
    }

    private string? SelectedUserId => (UserChoice.SelectedItem as UserFilter)?.Id;

    private void OnSessionUserChanged(object sender, SelectionChangedEventArgs e)
    {
        if (UserChoice.SelectedItem is null) return;
        if (_sessionsLoaded) _ = ViewModel.LoadSessionsAsync(SelectedUserId);
    }

    private void OnRefreshSessions(object sender, RoutedEventArgs e) => _ = ViewModel.LoadSessionsAsync(SelectedUserId);

    private void OnLoadMoreSessions(object sender, RoutedEventArgs e) => _ = ViewModel.LoadSessionsAsync(SelectedUserId, more: true);

    private List<AdminSessionRow> SelectedSessions => SessionList.SelectedItems.OfType<AdminSessionRow>().ToList();

    private void OnSessionSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var count = SessionList.SelectedItems.Count;
        DeleteSessionsButton.IsEnabled = count > 0;
        DeleteSessionsText.Text = count > 1 ? $"Delete {count}" : "Delete";
    }

    private void OnDeleteSelectedSessions(object sender, RoutedEventArgs e) => _ = ConfirmDeleteSessionsAsync(SelectedSessions);

    private void OnSessionKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Delete || SessionList.SelectedItems.Count == 0) return;
        e.Handled = true;
        _ = ConfirmDeleteSessionsAsync(SelectedSessions);
    }

    private void OnSessionContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if ((args.OriginalSource as FrameworkElement)?.DataContext is not AdminSessionRow row) return;
        args.Handled = true;
        var rows = SessionList.SelectedItems.Contains(row) ? SelectedSessions : [row];
        var delete = new MenuFlyoutItem
        {
            Text = rows.Count == 1 ? "Delete Session" : $"Delete {rows.Count} Sessions",
            Icon = new SymbolIcon(Symbol.Delete),
        };
        delete.Click += (_, _) => _ = ConfirmDeleteSessionsAsync(rows);
        var menu = new MenuFlyout();
        menu.Items.Add(delete);
        ShowMenu(menu, sender, args);
    }

    private async Task ConfirmDeleteSessionsAsync(List<AdminSessionRow> rows)
    {
        if (rows.Count == 0) return;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = rows.Count == 1 ? "Delete this listening session?" : $"Delete {rows.Count} listening sessions?",
            Content = "Their listening time is removed from stats. Progress isn't changed. This can't be undone.",
            PrimaryButtonText = "Delete",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary) await ViewModel.DeleteSessionsAsync(rows);
    }

    private void OnBackUp(object sender, RoutedEventArgs e) => _ = ViewModel.BackUpAsync();

    private void OnRefreshBackups(object sender, RoutedEventArgs e) => _ = ViewModel.LoadBackupsAsync();

    private async void OnDeleteBackup(object sender, RoutedEventArgs e)
    {
        if (Clicked.Item<AdminBackupRow>(sender) is not { } row) return;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Delete this backup?",
            Content = $"{row.Title}\nThe backup file is removed from the server. This can't be undone.",
            PrimaryButtonText = "Delete Backup",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary) await ViewModel.DeleteBackupAsync(row);
    }

    private static void ShowMenu(MenuFlyout menu, UIElement target, ContextRequestedEventArgs args)
    {
        if (args.TryGetPosition(target, out var point))
            menu.ShowAt(target, new Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowOptions { Position = point });
        else
            menu.ShowAt((FrameworkElement)(args.OriginalSource as FrameworkElement ?? (FrameworkElement)target));
    }
}
