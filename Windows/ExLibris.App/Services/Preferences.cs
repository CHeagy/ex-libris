using ExLibris.Core.Diagnostics;
using ExLibris.Core.Storage;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Networking.Connectivity;

namespace ExLibris.App.Services;

public static class Preferences
{
    private static Settings Settings => AppServices.Settings;

    public static readonly double[] SkipChoices = [10, 15, 30, 45, 60];

    public static event Action<string>? Changed;

    public static double SkipForward
    {
        get => Settings.GetDouble(SettingKeys.SkipForward) is { } v && v > 0 ? v : 30;
        set => Set(SettingKeys.SkipForward, value);
    }

    public static double SkipBackward
    {
        get => Settings.GetDouble(SettingKeys.SkipBackward) is { } v && v > 0 ? v : 15;
        set => Set(SettingKeys.SkipBackward, value);
    }

    public static bool RewindOnResume
    {
        get => Settings.GetBool(SettingKeys.RewindOnResume, true);
        set => Set(SettingKeys.RewindOnResume, value);
    }

    /// <summary>Playback on another device on this account pauses this one.</summary>
    public static bool PauseWhenOtherDevicePlays
    {
        get => Settings.GetBool(SettingKeys.PauseWhenOtherDevicePlays, true);
        set => Set(SettingKeys.PauseWhenOtherDevicePlays, value);
    }

    public static bool ChapterProgressInMediaControls
    {
        get => Settings.GetBool(SettingKeys.ChapterProgressInMediaControls, true);
        set => Set(SettingKeys.ChapterProgressInMediaControls, value);
    }

    /// <summary>Closing the window while a book plays leaves it playing, with an icon by the clock.</summary>
    public static bool KeepPlayingInNotificationArea
    {
        get => Settings.GetBool(SettingKeys.KeepPlayingInNotificationArea, true);
        set => Set(SettingKeys.KeepPlayingInNotificationArea, value);
    }

    public static bool NotifyDownloads
    {
        get => Settings.GetBool(SettingKeys.NotifyDownloads, true);
        set => Set(SettingKeys.NotifyDownloads, value);
    }

    public static bool NotifySleepTimer
    {
        get => Settings.GetBool(SettingKeys.NotifySleepTimer, true);
        set => Set(SettingKeys.NotifySleepTimer, value);
    }

    public static bool NotifyFinished
    {
        get => Settings.GetBool(SettingKeys.NotifyFinished, true);
        set => Set(SettingKeys.NotifyFinished, value);
    }

    public static string Appearance
    {
        get
        {
            var value = Settings.GetString(SettingKeys.Appearance);
            return value is "light" or "dark" ? value : "system";
        }
        set
        {
            Settings.Set(SettingKeys.Appearance, value);
            Changed?.Invoke(SettingKeys.Appearance);
        }
    }

    public static bool AllowMeteredDownloads
    {
        get => Settings.GetBool(SettingKeys.AllowMeteredDownloads);
        set
        {
            Set(SettingKeys.AllowMeteredDownloads, value);
            if (value) AppServices.Downloads.ResumeIncomplete();
        }
    }

    private static void Set(string key, double value)
    {
        Settings.Set(key, value);
        Changed?.Invoke(key);
    }

    private static void Set(string key, bool value)
    {
        Settings.Set(key, value);
        Changed?.Invoke(key);
    }

    public static bool IsMetered()
    {
        try
        {
            if (NetworkInformation.GetInternetConnectionProfile()?.GetConnectionCost() is not { } cost) return false;
            return cost.NetworkCostType is NetworkCostType.Fixed or NetworkCostType.Variable || cost.Roaming || cost.OverDataLimit;
        }
        catch (Exception e)
        {
            Log.Error("Couldn't tell whether the connection is metered", e);
            return false;
        }
    }

    public static bool DownloadsHeld => !AllowMeteredDownloads && IsMetered();

    public static void WatchMeteredConnections()
    {
        var downloads = AppServices.Downloads;
        downloads.MayTransfer = () => !DownloadsHeld;
        NetworkInformation.NetworkStatusChanged += _ => AppServices.OnUI(() =>
        {
            if (!DownloadsHeld && AppServices.Api.Connectivity.HasNetwork) downloads.ResumeIncomplete();
        });
    }

    public static void ApplyAppearance(Window window)
    {
        void Apply()
        {
            var appearance = Appearance;
            if (window.Content is FrameworkElement root)
                root.RequestedTheme = appearance switch { "light" => ElementTheme.Light, "dark" => ElementTheme.Dark, _ => ElementTheme.Default };
            window.AppWindow.TitleBar.PreferredTheme = appearance switch
            {
                "light" => TitleBarTheme.Light,
                "dark" => TitleBarTheme.Dark,
                _ => TitleBarTheme.UseDefaultAppMode,
            };
        }
        Apply();
        Changed += key => { if (key == SettingKeys.Appearance) Apply(); };
    }
}
