using ExLibris.App.Services;
using ExLibris.Core.Diagnostics;
using ExLibris.Core.Downloads;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Windows.System;

namespace ExLibris.App.Views;

public sealed partial class ShellPage : Page
{
    public AppState State => AppServices.State;
    public Updater Updater => AppServices.Updater;

    private static readonly Dictionary<string, Type> Sections = new()
    {
        ["home"] = typeof(HomePage),
        ["books"] = typeof(BooksPage),
        ["series"] = typeof(SeriesPage),
        ["authors"] = typeof(AuthorsPage),
        ["lists"] = typeof(ListsPage),
        ["downloads"] = typeof(DownloadsPage),
        ["stats"] = typeof(StatsPage),
        ["settings"] = typeof(SettingsPage),
        ["admin"] = typeof(AdminPage),
    };

    public ShellPage()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            var start = Helpers.TestHooks.Value("--page");
            UpdateLibraryLabels();
            UpdateAccountInfo();
            AdminPage.StartSection = Helpers.TestHooks.Value("--admin");
            Go(start is not null && ItemFor(start) is { Visibility: Visibility.Visible } ? start : "home");
            UpdateAccountInfo();
            State.PropertyChanged += OnStateChanged;
            Navigation.PageRequested += OnPageRequested;
            Navigation.SectionRequested += OnSectionRequested;
            Navigation.BackRequested += OnBackButton;
            Updater.PropertyChanged += OnUpdaterChanged;
            UpdateUpdateBar();
            if (Helpers.TestHooks.Value("--open-item") is { } itemId)
                _ = OpenItemForTestingAsync(itemId);
            if (ReaderPage.TestFile is { } file) _ = OpenReaderForTestingAsync(file);
            if (Helpers.TestHooks.Value("--tab-walk") is { } walk) _ = Helpers.TabWalk.RunAsync(XamlRoot, walk);
        if (Helpers.TestHooks.Has("--log-tooltips")) Helpers.ToolTipLog.Start(XamlRoot);
        if (Helpers.TestHooks.Has("--headings")) _ = Helpers.TabWalk.ListHeadingsAsync(XamlRoot);
        };
        Unloaded += (_, _) =>
        {
            State.PropertyChanged -= OnStateChanged;
            Navigation.PageRequested -= OnPageRequested;
            Navigation.SectionRequested -= OnSectionRequested;
            Navigation.BackRequested -= OnBackButton;
            Updater.PropertyChanged -= OnUpdaterChanged;
        };

        // These shortcuts belong to the whole window; without this, WinUI shows one of them ("Alt+Left", "F5") as a
        // tooltip wherever the pointer rests on something that has no tooltip of its own.
        KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
        var altLeft = new KeyboardAccelerator { Key = VirtualKey.Left, Modifiers = VirtualKeyModifiers.Menu };
        altLeft.Invoked += (_, e) => e.Handled = GoBack();
        KeyboardAccelerators.Add(altLeft);

        var ctrlB = new KeyboardAccelerator { Key = VirtualKey.B, Modifiers = VirtualKeyModifiers.Control };
        ctrlB.Invoked += (_, e) => e.Handled = BookmarkActions.AddAtCurrentPosition() is not null;
        KeyboardAccelerators.Add(ctrlB);

        var ctrl = VirtualKeyModifiers.Control;
        var ctrlShift = VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift;
        Shortcut(VirtualKey.P, ctrl, () => Playing(p => p.TogglePlayPause()));
        Shortcut(VirtualKey.Left, ctrl, () => !Typing() && Playing(p => p.SkipBack()));
        Shortcut(VirtualKey.Right, ctrl, () => !Typing() && Playing(p => p.SkipForward()));
        Shortcut(VirtualKey.Left, ctrlShift, () => !Typing() && Playing(p => p.PreviousChapter(), needsChapters: true));
        Shortcut(VirtualKey.Right, ctrlShift, () => !Typing() && Playing(p => p.NextChapter(), needsChapters: true));
        Shortcut(VirtualKey.L, ctrl, () =>
        {
            if (!Player.HasItem) return false;
            _ = Controls.NowPlayingBar.OpenPlayingBookAsync();
            return true;
        });
        Shortcut(VirtualKey.M, ctrlShift, () => Playing(_ => MiniPlayer.Open()));
        Shortcut(VirtualKey.Up, ctrl, () => !Typing() && Controls.VolumeButton.Step(this, +1));
        Shortcut(VirtualKey.Down, ctrl, () => !Typing() && Controls.VolumeButton.Step(this, -1));
        for (var n = 1; n <= 9; n++)
        {
            var position = n;
            Shortcut(VirtualKey.Number0 + n, ctrl, () => GoToPosition(position));
        }
        PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(this).Properties.PointerUpdateKind == PointerUpdateKind.XButton1Pressed) e.Handled = GoBack();
        };
    }

    private void OnStateChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppState.AccountType) or nameof(AppState.ServerDisplay)) UpdateAccountInfo();
        if (e.PropertyName is nameof(AppState.SelectedLibrary))
        {
            UpdateLibraryLabels();
            if (!Sections.ContainsValue(ContentFrame.CurrentSourcePageType) || Nav.SelectedItem is NavigationViewItem { Visibility: Visibility.Collapsed })
            {
                var tag = Nav.SelectedItem is NavigationViewItem { Visibility: Visibility.Visible, Tag: string t } ? t : "home";
                Go(tag, force: true);
                ContentFrame.BackStack.Clear();
                Navigation.SetCanGoBack(false);
            }
        }
    }

    private static Player Player => AppServices.Player;

    private void Shortcut(VirtualKey key, VirtualKeyModifiers modifiers, Func<bool> action)
    {
        var accelerator = new KeyboardAccelerator { Key = key, Modifiers = modifiers };
        accelerator.Invoked += (_, e) => e.Handled = action();
        KeyboardAccelerators.Add(accelerator);
    }

    private static bool Playing(Action<Player> action, bool needsChapters = false)
    {
        if (!Player.HasItem || needsChapters && Player.Chapters.Count == 0) return false;
        action(Player);
        return true;
    }

    private bool Typing() =>
        FocusManager.GetFocusedElement(XamlRoot) is TextBox or PasswordBox or RichEditBox or AutoSuggestBox;

    private bool GoToPosition(int position)
    {
        var tag = Nav.MenuItems.OfType<NavigationViewItem>()
            .Where(i => i.Visibility == Visibility.Visible)
            .ElementAtOrDefault(position - 1)?.Tag as string;
        if (tag is null) return false;
        Go(tag);
        return true;
    }

    private NavigationViewItem? ItemFor(string tag) =>
        Nav.MenuItems.Concat(Nav.FooterMenuItems).OfType<NavigationViewItem>().FirstOrDefault(i => (string)i.Tag == tag);

    private void UpdateLibraryLabels()
    {
        var podcasts = State.SelectedLibrary?.IsPodcastLibrary == true;
        BooksItem.Content = podcasts ? "Podcasts" : "Books";
        SeriesItem.Visibility = AuthorsItem.Visibility = podcasts ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UpdateAccountInfo()
    {
        AccountInfoItem.Text = string.Join(" · ", new[] { State.AccountTypeLabel, State.ServerDisplay }
            .Where(s => !string.IsNullOrEmpty(s)));
        AdminItem.Visibility = State.IsAdmin ? Visibility.Visible : Visibility.Collapsed;
        if (!State.IsAdmin && ContentFrame.CurrentSourcePageType == typeof(AdminPage)) Go("home", force: true);
    }

    private void OnSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if ((args.SelectedItem as NavigationViewItem)?.Tag is string tag) Go(tag);
    }

    private void OnItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (args.InvokedItemContainer?.Tag is string tag) Go(tag);
    }

    private void Go(string tag, bool force = false)
    {
        if (!Sections.TryGetValue(tag, out var page)) return;
        if (ItemFor(tag) is { } item && !ReferenceEquals(Nav.SelectedItem, item)) Nav.SelectedItem = item;
        if (force || ContentFrame.CurrentSourcePageType != page) ContentFrame.Navigate(page);
    }

    private void OnPageRequested(Type page, object? parameter) => ContentFrame.Navigate(page, parameter);

    private void OnSectionRequested(string tag) => Go(tag);

    private void OnUpdaterChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Services.Updater.Available)) UpdateUpdateBar();
    }

    private void OnBackButton() => GoBack();

    private bool GoBack()
    {
        if (!ContentFrame.CanGoBack) return false;
        ContentFrame.GoBack();
        return true;
    }

    private void OnNavigated(object sender, NavigationEventArgs e)
    {
        Navigation.SetCanGoBack(ContentFrame.CanGoBack);
        var tag = Sections.FirstOrDefault(s => s.Value == e.SourcePageType).Key;
        if (tag is not null && ItemFor(tag) is { } item && !ReferenceEquals(Nav.SelectedItem, item)) Nav.SelectedItem = item;
    }

    private void OnInstallUpdate(object sender, RoutedEventArgs e) => _ = Updater.InstallAsync();

    private void OnUpdateLater(InfoBar sender, object args) => Updater.Dismiss();

    private void UpdateUpdateBar()
    {
        if (Updater.Available is not { } update) return;
        UpdateBar.Message = $"Ex Libris {update.Version} is ready to install.";
        UpdateChangesLink.NavigateUri = Services.UpdateConfig.Changes(update.Version);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(UpdateChangesLink, $"What's new in version {update.Version}");
    }

    private void OnSignOut(object sender, RoutedEventArgs e) => _ = AccountActions.SignOutAsync(XamlRoot);

    private const string AccountMenuTag = "account-switch";

    /// <summary>Lists the other saved accounts, and Add Account, below the account's own line.</summary>
    private void OnAccountMenuOpening(object? sender, object e)
    {
        foreach (var old in AccountMenu.Items.Where(i => i.Tag as string == AccountMenuTag).ToList()) AccountMenu.Items.Remove(old);
        var at = AccountMenu.Items.IndexOf(AccountInfoItem) + 2;
        var added = new List<MenuFlyoutItemBase>();
        foreach (var account in State.OtherAccounts)
        {
            var item = new MenuFlyoutItem
            {
                Text = $"{account.Username} · {account.Host}",
                Icon = new FontIcon { Glyph = "\uE77B" },
                Tag = AccountMenuTag,
            };
            var id = account.Id;
            item.Click += (_, _) => _ = AccountActions.SwitchAsync(id);
            added.Add(item);
        }
        var add = new MenuFlyoutItem { Text = "Add Account…", Icon = new FontIcon { Glyph = "\uE8FA" }, Tag = AccountMenuTag };
        add.Click += (_, _) => _ = AccountActions.AddAsync();
        added.Add(add);
        added.Add(new MenuFlyoutSeparator { Tag = AccountMenuTag });
        foreach (var item in added) AccountMenu.Items.Insert(at++, item);
    }

    private void OnListeningStats(object sender, RoutedEventArgs e) => Go("stats");

    private void OnChangePassword(object sender, RoutedEventArgs e) => _ = AccountActions.ChangePasswordAsync(XamlRoot);

    private static async Task OpenReaderForTestingAsync(string file)
    {
        await Task.Delay(TimeSpan.FromSeconds(3));
        Navigation.OpenReader(DownloadActions.ToItem(new SavedEbook
        {
            ItemId = "reader-test", Title = Path.GetFileNameWithoutExtension(file), Format = Path.GetExtension(file).TrimStart('.'),
        }));
    }

    private static async Task OpenItemForTestingAsync(string itemId)
    {
        try
        {
            Navigation.OpenItem(await AppServices.Api.ItemAsync(itemId));
        }
        catch (Exception e)
        {
            Log.Error($"Couldn't open {itemId}", e);
            if (AppServices.Downloads.Record(itemId) is { } record) Navigation.OpenItem(DownloadActions.ToItem(record));
        }
    }
}
