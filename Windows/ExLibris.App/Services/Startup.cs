using ExLibris.Core.Diagnostics;
using Microsoft.Win32;

namespace ExLibris.App.Services;

/// <summary>
/// Starting Ex Libris when you sign in to Windows (off unless turned on in Settings). It's an entry in the current
/// user's Run key, which Task Manager's Startup apps page also lists and can turn off. Started that way, the app
/// waits by the clock with its window hidden.
/// </summary>
public static class Startup
{
    public const string BackgroundSwitch = "--background";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "Ex Libris";
    // Where Task Manager's Startup apps page records an entry it turned off (first byte odd = off).
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    /// <summary>Only the installed copy: a development copy would leave Windows starting a build folder.</summary>
    public static bool IsAvailable => Updater.IsInstalledCopy;

    private static string Command => $"\"{Environment.ProcessPath}\" {BackgroundSwitch}";

    public static bool IsOn
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey);
                using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey);
                var turnedOff = approved?.GetValue(ValueName) is byte[] { Length: > 0 } state && (state[0] & 1) == 1;
                return IsAvailable && !turnedOff && key?.GetValue(ValueName) is string value
                    && string.Equals(value, Command, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            {
                return false;
            }
        }
    }

    public static bool Set(bool on)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (on && IsAvailable) key.SetValue(ValueName, Command);
            else key.DeleteValue(ValueName, throwOnMissingValue: false);
            using (var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey, writable: true))
                approved?.DeleteValue(ValueName, throwOnMissingValue: false);   // so Task Manager doesn't keep it off
            Log.Info(on ? "Starts with Windows" : "Doesn't start with Windows");
            return true;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            Log.Error("Couldn't change starting with Windows", e);
            return false;
        }
    }
}
