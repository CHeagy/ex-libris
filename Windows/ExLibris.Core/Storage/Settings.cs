using System.Text.Json;
using System.Text.Json.Nodes;

namespace ExLibris.Core.Storage;

/// <summary>
/// Small preferences (the server address, the account's name, the chosen library...), saved as
/// JSON. Never holds passwords or tokens: those are in <see cref="TokenStore"/>.
/// The app is unpackaged, so this stands in for ApplicationData.LocalSettings.
/// </summary>
public sealed class Settings
{
    private readonly string _file;
    private readonly object _lock = new();
    private readonly JsonObject _values;

    public Settings(string? file = null)
    {
        _file = file ?? AppPaths.SettingsFile;
        _values = Load(_file);
    }

    private static JsonObject Load(string file)
    {
        try
        {
            if (File.Exists(file) && JsonNode.Parse(File.ReadAllText(file)) is JsonObject obj) return obj;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            Diagnostics.Log.Error("Couldn't read the settings file; starting afresh", e);
        }
        return new JsonObject();
    }

    public string? GetString(string key)
    {
        lock (_lock) return _values[key] is JsonValue v && v.TryGetValue(out string? s) ? s : null;
    }

    public bool GetBool(string key, bool fallback = false)
    {
        lock (_lock) return _values[key] is JsonValue v && v.TryGetValue(out bool b) ? b : fallback;
    }

    public double? GetDouble(string key)
    {
        lock (_lock) return _values[key] is JsonValue v && v.TryGetValue(out double d) ? d : null;
    }

    public void Set(string key, string? value) => Store(key, value is null ? null : JsonValue.Create(value));
    public void Set(string key, bool value) => Store(key, JsonValue.Create(value));
    public void Set(string key, double value) => Store(key, JsonValue.Create(value));
    public void Remove(string key) => Store(key, null);

    private void Store(string key, JsonNode? value)
    {
        lock (_lock)
        {
            if (value is null) _values.Remove(key); else _values[key] = value;
            Save();
        }
    }

    /// <summary>Writes to a temporary file and swaps it in, so a crash can't leave half a file.</summary>
    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            var temp = _file + ".tmp";
            File.WriteAllText(temp, _values.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, _file, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Diagnostics.Log.Error("Couldn't save settings", e);
        }
    }
}

/// <summary>Names of the saved settings, in one place.</summary>
public static class SettingKeys
{
    public const string ServerUrl = "serverURL";
    /// <summary>The address last typed on the sign-in page, offered again next time.</summary>
    public const string LastServer = "lastServer";
    public const string DeviceId = "deviceId";
    public const string Username = "username";
    public const string AccountType = "accountType";
    public const string MayUpdate = "mayUpdate";
    public const string MayUpload = "mayUpload";
    public const string MayDelete = "mayDelete";
    public const string MayDownload = "mayDownload";
    public const string SelectedLibraryId = "selectedLibraryId";
    /// <summary>The Books list's order: "Title", "Author", "Added" or "Duration".</summary>
    public const string LibrarySort = "librarySort";
    /// <summary>Listening speed, kept between books and launches.</summary>
    public const string PlaybackRate = "playbackRate";
    /// <summary>The reader's page: "auto", "light", "sepia" or "dark".</summary>
    public const string ReaderTheme = "readerTheme";
    /// <summary>The reader's text size, in percent.</summary>
    public const string ReaderFontSize = "readerFontSize";
    /// <summary>Seconds the forward button skips (10, 15, 30, 45 or 60; 30 if unset).</summary>
    public const string SkipForward = "skipForward";
    /// <summary>Seconds the back button skips (15 if unset).</summary>
    public const string SkipBackward = "skipBackward";
    /// <summary>Whether to back up a little after a long pause (on if unset).</summary>
    public const string RewindOnResume = "rewindOnResume";
    /// <summary>Whether Windows' media controls show the chapter's progress rather than the book's (on if unset).</summary>
    public const string ChapterProgressInMediaControls = "chapterProgressOnLockScreen";
    /// <summary>"system", "light" or "dark".</summary>
    public const string Appearance = "appearance";
    /// <summary>Whether audiobooks download on a metered connection (off if unset).</summary>
    public const string AllowMeteredDownloads = "allowMeteredDownloads";
    /// <summary>When the app last asked the update server (ISO 8601).</summary>
    public const string LastUpdateCheck = "lastUpdateCheck";
    /// <summary>A version whose "update available" bar was closed with Later.</summary>
    public const string DismissedUpdate = "dismissedUpdate";
}
