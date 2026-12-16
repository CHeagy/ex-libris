using ExLibris.Core.Diagnostics;
using ExLibris.Core.Storage;

namespace ExLibris.App.Services;

/// <summary>
/// Does what a jump list entry, a shortcut link (exlibris://…), the notification area icon or a notification asks.
/// </summary>
public static class Commands
{
    private const double VolumeStep = 0.05;

    private static Player Player => AppServices.Player;

    public static void Run(LaunchAction? action)
    {
        if (action is null) return;
        Log.Info($"Command: {action}");
        switch (action)
        {
            case LaunchAction.Open:
                App.BringToFront();
                return;
            case LaunchAction.Quit:
                App.Quit();
                return;
        }
        if (!AppServices.State.IsSignedIn)
        {
            App.BringToFront();   // to the sign-in page: nothing else works until then
            return;
        }

        switch (action)
        {
            case LaunchAction.Play play:
                _ = Player.PlayAsync(play.ItemId, play.EpisodeId);
                break;
            case LaunchAction.Resume:
                Resume();
                break;
            case LaunchAction.Pause when Player.HasItem:
                Player.Pause();
                break;
            case LaunchAction.PlayPause when Player.HasItem:
                Player.TogglePlayPause();
                break;
            case LaunchAction.PlayPause:
                Resume();
                break;
            case LaunchAction.Skip skip when Player.HasItem:
                var by = skip.Seconds ?? (skip.Direction < 0 ? Player.SkipBackSeconds : Player.SkipForwardSeconds);
                Player.Seek(Player.CurrentTime + skip.Direction * by);
                break;
            case LaunchAction.Chapter { Direction: > 0 } when Player.HasItem:
                Player.NextChapter();
                break;
            case LaunchAction.Chapter when Player.HasItem:
                Player.PreviousChapter();
                break;
            case LaunchAction.Sleep { EndOfChapter: true } when Player.HasItem:
                Player.SetSleepTimerEndOfChapter();
                break;
            case LaunchAction.Sleep sleep when Player.HasItem || sleep.Minutes is null:
                Player.SetSleepTimer(sleep.Minutes);
                break;
            case LaunchAction.Speed { Rate: { } rate }:
                Player.SetRate(rate);
                break;
            case LaunchAction.Speed speed:
                Player.SetRate(NextRate(Player.Rate, speed.Step));
                break;
            case LaunchAction.Volume { Level: { } level }:
                Player.SetVolume(level);
                break;
            case LaunchAction.Volume volume:
                Player.ChangeVolume(volume.Step * VolumeStep);
                break;
            case LaunchAction.Mute:
                Player.ToggleMute();
                break;
            case LaunchAction.MiniPlayer:
                MiniPlayer.Open();
                break;
            case LaunchAction.ShowItem show:
                App.BringToFront();
                _ = OpenItemAsync(show.ItemId);
                break;
            default:
                Log.Info("Nothing to do: nothing is playing");
                break;
        }
    }

    /// <summary>Carries on with the current book, or plays the one listened to last that isn't finished.</summary>
    private static void Resume()
    {
        if (Player.HasItem)
        {
            Player.Resume();
            return;
        }
        var next = Recent.Entries.FirstOrDefault(e => AppServices.State.Progress(e.ItemId, e.EpisodeId)?.IsFinished != true);
        if (next is not null) _ = Player.PlayAsync(next.ItemId, next.EpisodeId);
        else Log.Info("Nothing to resume");
    }

    private static RecentlyPlayed Recent => Taskbar.Recent;

    /// <summary>The next speed choice up or down from this one.</summary>
    public static double NextRate(double current, int step)
    {
        var rates = Player.Rates;
        return step > 0
            ? rates.FirstOrDefault(r => r > current + 0.001, rates[^1])
            : rates.LastOrDefault(r => r < current - 0.001, rates[0]);
    }

    private static async Task OpenItemAsync(string itemId)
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
