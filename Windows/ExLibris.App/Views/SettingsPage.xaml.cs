using ExLibris.App.Services;
using ExLibris.Core.Api;
using ExLibris.Core.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace ExLibris.App.Views;

public sealed partial class SettingsPage : Page
{
    private static AppState State => AppServices.State;
    public Updater Updater => AppServices.Updater;
    private bool _loading;

    public SettingsPage()
    {
        InitializeComponent();
        foreach (var seconds in Preferences.SkipChoices)
        {
            SkipForwardChoice.Items.Add(new ComboBoxItem { Content = $"{seconds:0} seconds", Tag = seconds });
            SkipBackChoice.Items.Add(new ComboBoxItem { Content = $"{seconds:0} seconds", Tag = seconds });
        }
        foreach (var link in Core.Storage.ShortcutLinks.All) LinksList.Children.Add(LinkRow(link));
    }

    /// <summary>One shortcut link and what it does; the link can be selected and copied.</summary>
    private static UIElement LinkRow(Core.Storage.ShortcutLinks.Link link)
    {
        var row = new StackPanel();
        row.Children.Add(new TextBlock
        {
            Text = link.Address, IsTextSelectionEnabled = true, FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Cascadia Mono, Consolas"),
        });
        row.Children.Add(new TextBlock { Text = link.Description, TextWrapping = TextWrapping.Wrap, Opacity = 0.75, FontSize = 12 });
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(row, $"{link.Address}: {link.Description}");
        return row;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _loading = true;
        ServerText.Text = State.ServerDisplay;
        UserText.Text = State.AccountSummary;
        AppearanceChoice.SelectedIndex = Preferences.Appearance switch { "light" => 1, "dark" => 2, _ => 0 };
        SkipForwardChoice.SelectedIndex = Array.IndexOf(Preferences.SkipChoices, Preferences.SkipForward);
        SkipBackChoice.SelectedIndex = Array.IndexOf(Preferences.SkipChoices, Preferences.SkipBackward);
        ChapterProgressSwitch.IsOn = Preferences.ChapterProgressInMediaControls;
        RewindSwitch.IsOn = Preferences.RewindOnResume;
        KeepPlayingSwitch.IsOn = Preferences.KeepPlayingInNotificationArea;
        StartupSwitch.IsOn = Startup.IsOn;
        StartupSwitch.IsEnabled = Startup.IsAvailable;
        StartupNote.Text = Startup.IsAvailable
            ? "Ex Libris waits by the clock, ready to play. Closing its window then leaves it there; right-click its icon to quit."
            : "Only the installed copy of Ex Libris can start with Windows.";
        NotifyDownloadsSwitch.IsOn = Preferences.NotifyDownloads;
        NotifySleepSwitch.IsOn = Preferences.NotifySleepTimer;
        NotifyFinishedSwitch.IsOn = Preferences.NotifyFinished;
        NotificationsOffRow.Visibility = Notifications.AllowedByWindows ? Visibility.Collapsed : Visibility.Visible;
        LinksNotInstalledNote.Visibility = Updater.IsInstalledCopy ? Visibility.Collapsed : Visibility.Visible;
        MeteredSwitch.IsOn = Preferences.AllowMeteredDownloads;
        VersionText.Text = AbsClient.ClientVersion;
        _loading = false;
        UpdateDownloads();
        AppServices.Downloads.Changed += UpdateDownloads;
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        AppServices.Downloads.Changed -= UpdateDownloads;
    }

    private void UpdateDownloads()
    {
        var downloads = AppServices.Downloads;
        var ebooks = AppServices.Ebooks;
        var count = downloads.Completed.Count + ebooks.Saved.Count;
        DownloadedButton.Content = count == 1 ? "1 title" : $"{count} titles";
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(DownloadedButton, $"Downloaded titles: {DownloadedButton.Content}");
        StorageText.Text = TextFormat.FileSize(downloads.TotalBytes + ebooks.TotalBytes);
        RemoveAllRow.Visibility = downloads.All.Count + ebooks.Saved.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnUpdateAction(object sender, RoutedEventArgs e) => _ = Updater.ActAsync();

    private void OnChangePassword(object sender, RoutedEventArgs e) => _ = AccountActions.ChangePasswordAsync(XamlRoot);

    private void OnSignOut(object sender, RoutedEventArgs e) => _ = AccountActions.SignOutAsync(XamlRoot);

    private void OnAppearanceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || AppearanceChoice.SelectedItem is not RadioButton { Tag: string choice }) return;
        Preferences.Appearance = choice;
    }

    private void OnSkipChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || sender is not ComboBox { SelectedItem: ComboBoxItem { Tag: double seconds } } box) return;
        if (box == SkipForwardChoice) Preferences.SkipForward = seconds;
        else Preferences.SkipBackward = seconds;
    }

    private void OnChapterProgressToggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        Preferences.ChapterProgressInMediaControls = ChapterProgressSwitch.IsOn;
        AppServices.Player.RefreshMediaControls();
    }

    private void OnRewindToggled(object sender, RoutedEventArgs e)
    {
        if (!_loading) Preferences.RewindOnResume = RewindSwitch.IsOn;
    }

    private void OnKeepPlayingToggled(object sender, RoutedEventArgs e)
    {
        if (!_loading) Preferences.KeepPlayingInNotificationArea = KeepPlayingSwitch.IsOn;
    }

    private void OnStartupToggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        if (!Startup.Set(StartupSwitch.IsOn))
        {
            _loading = true;
            StartupSwitch.IsOn = Startup.IsOn;
            _loading = false;
        }
    }

    private void OnNotifyToggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        if (ReferenceEquals(sender, NotifyDownloadsSwitch)) Preferences.NotifyDownloads = NotifyDownloadsSwitch.IsOn;
        else if (ReferenceEquals(sender, NotifySleepSwitch)) Preferences.NotifySleepTimer = NotifySleepSwitch.IsOn;
        else if (ReferenceEquals(sender, NotifyFinishedSwitch)) Preferences.NotifyFinished = NotifyFinishedSwitch.IsOn;
    }

    private void OnMeteredToggled(object sender, RoutedEventArgs e)
    {
        if (!_loading) Preferences.AllowMeteredDownloads = MeteredSwitch.IsOn;
    }

    private void OnShowDownloads(object sender, RoutedEventArgs e) => Navigation.ShowSection("downloads");

    private async void OnRemoveAll(object sender, RoutedEventArgs e)
    {
        var downloads = AppServices.Downloads;
        var ebooks = AppServices.Ebooks;
        var count = downloads.All.Count + ebooks.Saved.Count;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = count == 1 ? "Remove the download from this PC?" : $"Remove all {count} downloads from this PC?",
            PrimaryButtonText = "Remove All Downloads",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        foreach (var record in downloads.All) await DownloadActions.RemoveAsync(record.ItemId, record.EpisodeId);
        foreach (var book in ebooks.Saved) await DownloadActions.RemoveAsync(book.ItemId);
        UpdateDownloads();
    }
}
