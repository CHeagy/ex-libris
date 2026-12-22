using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ExLibris.Core.Storage;

/// <summary>A saved sign-in: one user on one server.</summary>
public sealed record AccountInfo(string Id, string? Server, string? Username)
{
    public string Host => Server is { } s && Uri.TryCreate(s, UriKind.Absolute, out var url) ? url.Host : Server ?? "";
}

/// <summary>Settings, saved as JSON. Keys in <see cref="SettingKeys.PerAccount"/> belong to the active account: each
/// saved account keeps its own values for them.</summary>
public sealed class Settings
{
    private const string AccountsKey = "accounts";
    private const string ActiveAccountKey = "activeAccount";
    private const string IdKey = "id";
    private const string LegacyKey = "movedFromSingleAccount";

    private readonly string _file;
    private readonly object _lock = new();
    private readonly JsonObject _values;

    public Settings(string? file = null)
    {
        _file = file ?? AppPaths.SettingsFile;
        _values = Load(_file);
        MoveSingleAccount();
        if (ActiveAccountId == SigningIn) RemoveAccount(SigningIn);
    }

    /// <summary>The id an account has while it's being signed in to, before the server says who the user is.</summary>
    public const string SigningIn = "signing-in";

    /// <summary>Settings from before multiple accounts hold one account's values at the top level: they become the
    /// first saved account.</summary>
    private void MoveSingleAccount()
    {
        lock (_lock)
        {
            if (_values[AccountsKey] is not null || _values[SettingKeys.ServerUrl] is not JsonValue server) return;
            var username = _values[SettingKeys.Username] is JsonValue u && u.TryGetValue(out string? name) ? name : null;
            var account = new JsonObject
            {
                [IdKey] = AccountId(server.GetValue<string>(), username),
                [LegacyKey] = true,
            };
            foreach (var key in SettingKeys.PerAccount)
            {
                if (_values[key] is not { } value) continue;
                _values.Remove(key);
                account[key] = value;
            }
            _values[AccountsKey] = new JsonArray(account);
            _values[ActiveAccountKey] = account[IdKey]!.GetValue<string>();
            Save();
        }
    }

    /// <summary>The same server and user always get the same id, so signing in again finds the account's downloads.</summary>
    public static string AccountId(string server, string? username)
    {
        var text = server.Trim().TrimEnd('/').ToLowerInvariant() + "\n" + (username ?? "").Trim().ToLowerInvariant();
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..12];
    }

    public string? ActiveAccountId
    {
        get { lock (_lock) return _values[ActiveAccountKey] is JsonValue v && v.TryGetValue(out string? id) ? id : null; }
    }

    /// <summary>The saved accounts, in the order they were added.</summary>
    public IReadOnlyList<AccountInfo> Accounts
    {
        get
        {
            lock (_lock)
            {
                return [.. AccountObjects().Select(a => new AccountInfo(
                    Text(a, IdKey)!, Text(a, SettingKeys.ServerUrl), Text(a, SettingKeys.Username)))];
            }
        }
    }

    /// <summary>The account moved from settings saved before multiple accounts, whose files are still where a single
    /// account kept them; null once they've been moved.</summary>
    public string? SingleAccountToMove
    {
        get
        {
            lock (_lock)
                return AccountObjects().FirstOrDefault(a => a[LegacyKey] is not null) is { } a ? Text(a, IdKey) : null;
        }
    }

    public void SingleAccountMoved()
    {
        lock (_lock)
        {
            foreach (var a in AccountObjects()) a.Remove(LegacyKey);
            Save();
        }
    }

    /// <summary>Makes this account active, adding it if it isn't saved yet. Null: no account is active.</summary>
    public void ActivateAccount(string? id)
    {
        lock (_lock)
        {
            if (id is null) _values.Remove(ActiveAccountKey);
            else
            {
                if (Find(id) is null) AccountList().Add(new JsonObject { [IdKey] = id });
                _values[ActiveAccountKey] = id;
            }
            Save();
        }
    }

    /// <summary>Gives a saved account a new id. If an account with that id is saved already, this one's values
    /// replace its values and this one is removed.</summary>
    public void RenameAccount(string from, string to)
    {
        lock (_lock)
        {
            if (from == to || Find(from) is not { } source) return;
            if (Find(to) is { } target)
            {
                foreach (var (key, value) in source.ToList())
                    if (key != IdKey) target[key] = value?.DeepClone();
                AccountList().Remove(source);
            }
            else source[IdKey] = to;
            if (ActiveAccountId == from) _values[ActiveAccountKey] = to;
            Save();
        }
    }

    public void RemoveAccount(string id)
    {
        lock (_lock)
        {
            if (Find(id) is { } account) AccountList().Remove(account);
            if (ActiveAccountId == id) _values.Remove(ActiveAccountKey);
            Save();
        }
    }

    private JsonArray AccountList()
    {
        if (_values[AccountsKey] is JsonArray list) return list;
        list = [];
        _values[AccountsKey] = list;
        return list;
    }

    private IEnumerable<JsonObject> AccountObjects() =>
        (_values[AccountsKey] as JsonArray ?? []).OfType<JsonObject>().Where(a => Text(a, IdKey) is not null);

    private JsonObject? Find(string id) => AccountObjects().FirstOrDefault(a => Text(a, IdKey) == id);

    private static string? Text(JsonObject o, string key) => o[key] is JsonValue v && v.TryGetValue(out string? s) ? s : null;

    /// <summary>Where a key's value lives: the active account's values for per-account keys, else the top level.</summary>
    private JsonObject Scope(string key) =>
        SettingKeys.PerAccount.Contains(key) && ActiveAccountId is { } id && Find(id) is { } account ? account : _values;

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
        lock (_lock) return Scope(key)[key] is JsonValue v && v.TryGetValue(out string? s) ? s : null;
    }

    public bool GetBool(string key, bool fallback = false)
    {
        lock (_lock) return Scope(key)[key] is JsonValue v && v.TryGetValue(out bool b) ? b : fallback;
    }

    public double? GetDouble(string key)
    {
        lock (_lock) return Scope(key)[key] is JsonValue v && v.TryGetValue(out double d) ? d : null;
    }

    public void Set(string key, string? value) => Store(key, value is null ? null : JsonValue.Create(value));
    public void Set(string key, bool value) => Store(key, JsonValue.Create(value));
    public void Set(string key, double value) => Store(key, JsonValue.Create(value));
    public void Remove(string key) => Store(key, null);

    private void Store(string key, JsonNode? value)
    {
        lock (_lock)
        {
            var scope = Scope(key);
            if (value is null) scope.Remove(key); else scope[key] = value;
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
    public const string PauseWhenOtherDevicePlays = "pauseWhenOtherDevicePlays";
    public const string ChapterProgressInMediaControls = "chapterProgressOnLockScreen";
    public const string Appearance = "appearance";
    public const string AllowMeteredDownloads = "allowMeteredDownloads";
    public const string KeepPlayingInNotificationArea = "keepPlayingInNotificationArea";
    public const string NotifyDownloads = "notifyDownloads";
    public const string NotifySleepTimer = "notifySleepTimer";
    public const string NotifyFinished = "notifyFinished";
    public const string LastUpdateCheck = "lastUpdateCheck";
    public const string DismissedUpdate = "dismissedUpdate";
    public const string MatchProvider = "matchProvider";
    public const string CoverProvider = "coverProvider";

    /// <summary>Keys each saved account has its own value for.</summary>
    public static readonly IReadOnlySet<string> PerAccount = new HashSet<string>
    {
        ServerUrl, Username, AccountType, MayUpdate, MayUpload, MayDelete, MayDownload, SelectedLibraryId, RecentlyPlayed,
    };
}
