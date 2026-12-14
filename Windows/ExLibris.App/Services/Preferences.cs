using ExLibris.Core.Diagnostics;
using ExLibris.Core.Storage;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Networking.Connectivity;

namespace ExLibris.App.Services;

/// <summary>
/// The choices on the Settings page, read from and saved to <see cref="Settings"/>, with the same
/// defaults as the Apple app.
/// </summary>
public static class Preferences
{
    private static Settings Settings => AppServices.Settings;

    /// <summary>The lengths the skip buttons can be set to, in seconds.</summary>
    public static readonly double[] SkipChoices = [10, 15, 30, 45, 60];

    /// <summary>A setting changed (its key).</summary>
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

    public static bool ChapterProgressInMediaControls
    {
        get => Settings.GetBool(SettingKeys.ChapterProgressInMediaControls, true);
        set => Set(SettingKeys.ChapterProgressInMediaControls, value);
    }

    /// <summary>"system", "light" or "dark".</summary>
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

    // ---- Metered connections ----

    /// <summary>
    /// Whether the PC is on a connection Windows treats as metered: a phone's hotspot, mobile data,
    /// or one set as metered in Windows Settings.
    /// </summary>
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

    /// <summary>Whether downloads are waiting because the connection is metered.</summary>
    public static bool DownloadsHeld => !AllowMeteredDownloads && IsMetered();

    /// <summary>Holds audiobook downloads on a metered connection unless allowed, and starts them when that changes.</summary>
    public static void WatchMeteredConnections()
    {
        var downloads = AppServices.Downloads;
        downloads.MayTransfer = () => !DownloadsHeld;
        NetworkInformation.NetworkStatusChanged += _ => AppServices.OnUI(() =>
        {
            if (!DownloadsHeld && AppServices.Api.Connectivity.HasNetwork) downloads.ResumeIncomplete();
        });
    }

    // ---- Appearance ----

    /// <summary>Gives the window (and its title bar) the chosen light or dark look, and keeps it up to date.</summary>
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
