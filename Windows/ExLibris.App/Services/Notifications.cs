using System.ComponentModel;
using System.Runtime.InteropServices;
using ExLibris.Core.Diagnostics;
using ExLibris.Core.Downloads;
using ExLibris.Core.Storage;
using Microsoft.UI.Dispatching;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;

namespace ExLibris.App.Services;

/// <summary>
/// Windows notifications: a download finished or failed, the sleep timer is about to pause, a book was finished.
/// Each kind has a switch in Settings, and none appear while you're using Ex Libris itself.
/// </summary>
public static class Notifications
{
    private const string SleepTag = "sleep";
    private const int SleepMoreMinutes = 15;

    private static DispatcherQueue? _ui;
    private static bool _ready;
    private static bool _sleepShown;

    private static Player Player => AppServices.Player;

    public static void Start(DispatcherQueue ui)
    {
        _ui = ui;
        try
        {
            if (!AppNotificationManager.IsSupported())
            {
                Log.Info("Notifications aren't supported here");
                return;
            }
            var manager = AppNotificationManager.Default;
            // Before Register, so a click while Ex Libris runs comes here rather than starting a second copy.
            manager.NotificationInvoked += (_, e) => Invoked(e.Arguments);
            manager.Register("Ex Libris", new Uri(Path.Combine(AppContext.BaseDirectory, "Assets", "Logo.png")));
            _ready = true;
        }
        catch (Exception e)
        {
            Log.Error("Notifications aren't available", e);
            return;
        }
        AppServices.Downloads.Ended += OnDownloadEnded;
        Player.Finished += OnFinished;
        Player.SleepTimerEnding += OnSleepTimerEnding;
        Player.PropertyChanged += OnPlayerChanged;
    }

    /// <summary>Whether Windows lets Ex Libris show notifications (Settings › System › Notifications).</summary>
    public static bool AllowedByWindows
    {
        get
        {
            try { return !_ready || AppNotificationManager.Default.Setting == AppNotificationSetting.Enabled; }
            catch (Exception) { return true; }
        }
    }

    /// <summary>For the uninstaller (--unregister): removes what Register put in the registry.</summary>
    public static void Unregister()
    {
        try { AppNotificationManager.Default.UnregisterAll(); }
        catch (Exception e) { Log.Error("Couldn't unregister notifications", e); }
    }

    /// <summary>A notification (or one of its buttons) was selected; arguments are those the notification carried.</summary>
    public static void Invoked(IDictionary<string, string> arguments)
    {
        var copy = new Dictionary<string, string>(arguments);
        _ui?.TryEnqueue(() =>
        {
            try { Act(copy); }
            catch (Exception e) { Log.Error("Couldn't act on a notification", e); }
        });
    }

    private static void Act(Dictionary<string, string> args)
    {
        var action = args.GetValueOrDefault("action");
        Log.Info($"Notification selected: {action ?? "(no action)"}");
        var item = args.GetValueOrDefault("item");
        var episode = args.GetValueOrDefault("episode");
        switch (action)
        {
            case "play" when item is not null:
                Commands.Run(new LaunchAction.Play(item, episode));
                break;
            case "open-item" when item is not null:
                Commands.Run(new LaunchAction.ShowItem(item));
                break;
            case "downloads":
                App.BringToFront();
                Navigation.ShowSection("downloads");
                break;
            case "sleep-more":
                Player.AddSleepTime(SleepMoreMinutes);
                if (Player.HasItem && !Player.IsPlaying) Player.Resume();
                break;
            case "sleep-off":
                Player.SetSleepTimer(null);
                break;
        }
    }

    private static void OnDownloadEnded(DownloadRecord record)
    {
        if (!Preferences.NotifyDownloads) return;
        var ok = record.IsComplete;
        var builder = new AppNotificationBuilder()
            .AddText(ok ? "Downloaded" : "Couldn't download")
            .AddText(record.Title)
            .AddText(ok ? record.PodcastTitle ?? record.Author ?? "Ready to play offline." : record.ErrorMessage ?? "Something went wrong.");
        if (ok)
        {
            builder.AddArgument("action", "open-item").AddArgument("item", record.ItemId);
            var play = new AppNotificationButton("Play").AddArgument("action", "play").AddArgument("item", record.ItemId);
            if (record.EpisodeId is { } episode) play.AddArgument("episode", episode);
            builder.AddButton(play);
        }
        else
        {
            builder.AddArgument("action", "downloads");
        }
        Show(builder, record.ItemId, tag: null);
    }

    private static void OnFinished(NowPlaying item)
    {
        if (!Preferences.NotifyFinished) return;
        var builder = new AppNotificationBuilder()
            .AddArgument("action", "open-item").AddArgument("item", item.ItemId)
            .AddText(item.EpisodeId is null ? "Finished the book" : "Finished the episode")
            .AddText(item.Title);
        if (!string.IsNullOrWhiteSpace(item.Author)) builder.AddText(item.Author);
        Show(builder, item.ItemId, tag: null);
    }

    private static void OnSleepTimerEnding()
    {
        if (!Preferences.NotifySleepTimer || !Player.HasItem) return;
        var builder = new AppNotificationBuilder()
            .AddArgument("action", "none")
            .AddText("Sleep timer")
            .AddText(Player.Sleep is { ChapterEnd: not null }
                ? $"{Player.Title} pauses at the end of this chapter, in about a minute."
                : $"{Player.Title} pauses in a minute.")
            .AddButton(new AppNotificationButton($"{SleepMoreMinutes} More Minutes").AddArgument("action", "sleep-more"))
            .AddButton(new AppNotificationButton("Turn Off Timer").AddArgument("action", "sleep-off"));
        _sleepShown = Show(builder, Player.ItemId, SleepTag);
    }

    private static void OnPlayerChanged(object? sender, PropertyChangedEventArgs e)
    {
        // The warning goes once the timer changes: it paused, or was put off or extended in the app.
        if (e.PropertyName != nameof(Player.Sleep) || !_sleepShown) return;
        _sleepShown = false;
        _ = RemoveAsync(SleepTag);
    }

    private static async Task RemoveAsync(string tag)
    {
        try { await AppNotificationManager.Default.RemoveByTagAsync(tag); }
        catch (Exception e) { Log.Info($"Couldn't remove a notification: {e.Message}"); }
    }

    private static bool Show(AppNotificationBuilder builder, string? coverFor, string? tag)
    {
        if (!_ready || UsingExLibris()) return false;
        try
        {
            if (coverFor is not null && CoverFile(coverFor) is { } cover)
                builder.SetAppLogoOverride(new Uri(cover), AppNotificationImageCrop.Default);
            var notification = builder.BuildNotification();
            if (tag is not null) notification.Tag = tag;
            AppNotificationManager.Default.Show(notification);
            return true;
        }
        catch (Exception e)
        {
            Log.Error("Couldn't show a notification", e);
            return false;
        }
    }

    private static string? CoverFile(string itemId)
    {
        var kept = AppServices.Downloads.CoverFile(itemId);
        return File.Exists(kept) ? kept : CoverLoader.SavedFile(itemId);
    }

    /// <summary>Whether one of Ex Libris's own windows (main window or mini player) is the one in use.</summary>
    private static bool UsingExLibris()
    {
        var window = GetForegroundWindow();
        return window != IntPtr.Zero && GetWindowThreadProcessId(window, out var process) != 0 && process == (uint)Environment.ProcessId;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
}
