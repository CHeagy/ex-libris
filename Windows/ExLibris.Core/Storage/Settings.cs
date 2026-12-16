using System.Text.Json;
using System.Text.Json.Nodes;

namespace ExLibris.Core.Storage;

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

public static class SettingKeys
{
    public const string ServerUrl = "serverURL";
    public const string LastServer = "lastServer";
    public const string DeviceId = "deviceId";
    public const string Username = "username";
    public const string AccountType = "accountType";
    public const string MayUpdate = "mayUpdate";
    public const string MayUpload = "mayUpload";
    public const string MayDelete = "mayDelete";
    public const string MayDownload = "mayDownload";
    public const string SelectedLibraryId = "selectedLibraryId";
    public const string RecentlyPlayed = "recentlyPlayed";
    public const string MiniPlayerPosition = "miniPlayerPosition";
    public const string LibrarySort = "librarySort";
    public const string PlaybackRate = "playbackRate";
    public const string Volume = "volume";
    public const string VolumeMuted = "volumeMuted";
    public const string ReaderTheme = "readerTheme";
    public const string ReaderFontSize = "readerFontSize";
    public const string SkipForward = "skipForward";
    public const string SkipBackward = "skipBackward";
    public const string RewindOnResume = "rewindOnResume";
    public const string ChapterProgressInMediaControls = "chapterProgressOnLockScreen";
    public const string Appearance = "appearance";
    public const string AllowMeteredDownloads = "allowMeteredDownloads";
    public const string KeepPlayingInNotificationArea = "keepPlayingInNotificationArea";
    public const string NotificationAreaHintShown = "notificationAreaHintShown";
    public const string NotifyDownloads = "notifyDownloads";
    public const string NotifySleepTimer = "notifySleepTimer";
    public const string NotifyFinished = "notifyFinished";
    public const string LastUpdateCheck = "lastUpdateCheck";
    public const string DismissedUpdate = "dismissedUpdate";
    public const string MatchProvider = "matchProvider";
    public const string CoverProvider = "coverProvider";
}
