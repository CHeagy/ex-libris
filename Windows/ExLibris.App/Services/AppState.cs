using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using ExLibris.Core.Api;
using ExLibris.Core.Diagnostics;
using ExLibris.Core.Playback;
using ExLibris.Core.Storage;

namespace ExLibris.App.Services;

/// <summary>
/// App-wide state: sign-in, the account, libraries and listening progress.
/// The Windows counterpart of ExLibris/App/AppModel.swift. Used from the UI thread.
/// </summary>
public sealed partial class AppState : ObservableObject
{
    private readonly AbsClient _api;
    private readonly Settings _settings;
    private readonly ResponseCache _cache;
    private Dictionary<string, MediaProgress> _progress = [];

    public AppState(AbsClient api, Settings settings, ResponseCache cache, LocalProgressStore localProgress)
    {
        _api = api;
        _settings = settings;
        _cache = cache;
        LocalProgress = localProgress;

        IsSignedIn = api.IsSignedIn;
        Username = settings.GetString(SettingKeys.Username);
        AccountType = settings.GetString(SettingKeys.AccountType);
        MayUpdate = settings.GetBool(SettingKeys.MayUpdate);
        MayUpload = settings.GetBool(SettingKeys.MayUpload);
        MayDelete = settings.GetBool(SettingKeys.MayDelete);
        MayDownload = settings.GetBool(SettingKeys.MayDownload, fallback: true);
        SelectedLibraryId = settings.GetString(SettingKeys.SelectedLibraryId);
        // Start from the libraries saved last time, so there's something to show while a slow
        // connection is still reaching the server.
        if (IsSignedIn) SetLibraries(api.CachedLibraries() ?? []);
        IsOnline = api.Connectivity.IsOnline;

        api.SignedOut += () => AppServices.OnUI(ResetSignedOutState);
        api.Connectivity.Changed += () => AppServices.OnUI(() => IsOnline = _api.Connectivity.IsOnline);
        api.Connectivity.Restored += () => AppServices.OnUI(() =>
        {
            ConnectionRestored?.Invoke();
            _ = FlushPendingProgressAsync();
            _ = BookmarkActions.FlushAsync();
        });
    }

    /// <summary>Listening positions saved on this PC, including ones the server hasn't had yet.</summary>
    public LocalProgressStore LocalProgress { get; }

    /// <summary>Raised on the UI thread when the server can be reached again after being out of reach.</summary>
    public event Action? ConnectionRestored;

    [ObservableProperty] public partial bool IsSignedIn { get; private set; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(AccountSummary), nameof(Initials))]
    public partial string? Username { get; private set; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(AccountSummary), nameof(IsAdmin), nameof(AccountTypeLabel))]
    public partial string? AccountType { get; private set; }
    [ObservableProperty] public partial bool MayUpdate { get; private set; }
    [ObservableProperty] public partial bool MayUpload { get; private set; }
    [ObservableProperty] public partial bool MayDelete { get; private set; }
    [ObservableProperty] public partial bool MayDownload { get; private set; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(SelectedLibrary))]
    public partial string? SelectedLibraryId { get; private set; }
    [ObservableProperty] public partial bool IsOnline { get; private set; }

    public ObservableCollection<Library> Libraries { get; } = [];

    public Library? SelectedLibrary =>
        Libraries.FirstOrDefault(l => l.Id == SelectedLibraryId) ?? Libraries.FirstOrDefault();

    /// <summary>The server's host name, for showing who you're signed in to.</summary>
    public string ServerDisplay => _api.ServerUrl?.Host ?? "";

    /// <summary>Admin and root accounts can scan libraries and manage users, sessions and backups.</summary>
    public bool IsAdmin => AccountType is "admin" or "root";

    public string? AccountTypeLabel => AccountType switch
    {
        "root" => "Root",
        "admin" => "Admin",
        "guest" => "Guest",
        "user" => "User",
        _ => null,
    };

    /// <summary>"claire (Admin)"</summary>
    public string AccountSummary =>
        AccountType is null or "user" ? Username ?? "" : $"{Username} ({AccountTypeLabel})";

    public string Initials => string.IsNullOrWhiteSpace(Username) ? "?" : Username.Trim()[..1].ToUpperInvariant();

    /// <summary>Your account's id on the server (known once the account has been read this session).</summary>
    public string? UserId { get; private set; }

    private void SetAccount(User user)
    {
        UserId = user.Id;
        Username = user.Username;
        _settings.Set(SettingKeys.Username, user.Username);
        AccountType = user.Type;
        _settings.Set(SettingKeys.AccountType, user.Type);
        MayUpdate = user.Permissions?.Update == true;
        _settings.Set(SettingKeys.MayUpdate, MayUpdate);
        MayUpload = user.Permissions?.Upload == true;
        _settings.Set(SettingKeys.MayUpload, MayUpload);
        MayDelete = user.Permissions?.Delete == true;
        _settings.Set(SettingKeys.MayDelete, MayDelete);
        MayDownload = user.Permissions?.Download != false;
        _settings.Set(SettingKeys.MayDownload, MayDownload);
    }

    // ---- Session ----

    public async Task SignInAsync(string server, string username, string password)
    {
        var response = await _api.LoginAsync(server, username, password);
        SetAccount(response.User);
        ApplyProgress(response.User.MediaProgress);
        ApplyBookmarks(response.User);
        if (SelectedLibraryId is null && response.UserDefaultLibraryId is { } id) SelectLibrary(id);
        OnPropertyChanged(nameof(ServerDisplay));
        IsSignedIn = true;
        await LoadLibrariesAsync();
    }

    public async Task SignOutAsync()
    {
        await _api.LogoutAsync();
        ResetSignedOutState();
    }

    /// <summary>
    /// Forgets everything the account left on this PC: tokens (already gone by now), saved server
    /// answers and progress. Later steps add downloaded e-books and saved positions here.
    /// </summary>
    private void ResetSignedOutState()
    {
        if (!IsSignedIn && Libraries.Count == 0) return;
        IsSignedIn = false;
        AccountType = null;
        MayUpdate = MayUpload = MayDelete = false;
        Libraries.Clear();
        OnPropertyChanged(nameof(SelectedLibrary));
        _progress = [];
        LocalProgress.Clear();
        // Saved e-books belong to the account; downloaded audio stays (the sign-out dialog says so).
        AppServices.Ebooks.RemoveAll();
        AppServices.EbookPositions.RemoveAll();
        AppServices.Bookmarks.Reset();
        _cache.RemoveAll();
        CoverLoader.Clear();
        foreach (var key in new[] { SettingKeys.AccountType, SettingKeys.MayUpdate, SettingKeys.MayUpload,
                                    SettingKeys.MayDelete, SettingKeys.MayDownload, SettingKeys.SelectedLibraryId })
            _settings.Remove(key);
        SelectedLibraryId = null;
        Log.Info("Signed-out state cleared");
    }

    /// <summary>Loads everything needed after launch. Safe to call repeatedly.</summary>
    public async Task BootstrapAsync()
    {
        if (!IsSignedIn) return;
        // Bookmarks made while away go first, so the account read next already has them.
        await BookmarkActions.FlushAsync();
        await Task.WhenAll(RefreshProgressAsync(), LoadLibrariesAsync());
        await FlushPendingProgressAsync();
    }

    public async Task LoadLibrariesAsync()
    {
        try
        {
            SetLibraries(await _api.LibrariesAsync());
        }
        catch (Exception e)
        {
            Log.Error("Couldn't load libraries", e);
        }
    }

    private void SetLibraries(List<Library> libraries)
    {
        Libraries.Clear();
        foreach (var library in libraries) Libraries.Add(library);
        if (libraries.Count > 0 && !libraries.Any(l => l.Id == SelectedLibraryId)) SelectLibrary(libraries[0].Id);
        OnPropertyChanged(nameof(SelectedLibrary));
    }

    public void SelectLibrary(string id)
    {
        SelectedLibraryId = id;
        _settings.Set(SettingKeys.SelectedLibraryId, id);
    }

    // ---- Progress ----

    /// <summary>Reads the account again: progress, permissions and whether the sign-in still holds.</summary>
    public async Task RefreshProgressAsync()
    {
        try
        {
            var me = await _api.MeAsync();
            SetAccount(me);
            ApplyProgress(me.MediaProgress);
            ApplyBookmarks(me);
        }
        catch (ApiException e) when (e.Kind == ApiErrorKind.Unauthorized)
        {
            // The refresh token was turned down: the SignedOut event takes it from here.
        }
        catch (Exception e)
        {
            Log.Error("Couldn't refresh the account", e);
        }
    }

    private void ApplyProgress(IEnumerable<MediaProgress> list)
    {
        var map = new Dictionary<string, MediaProgress>();
        foreach (var p in list)
            if (!map.TryGetValue(p.Key, out var old) || (p.LastUpdate ?? 0) > (old.LastUpdate ?? 0)) map[p.Key] = p;
        _progress = map;
        OnPropertyChanged(nameof(ProgressCount));
        ProgressChanged?.Invoke();
    }

    /// <summary>Your bookmarks as the server has them (when it sent them), with changes not yet sent laid over.</summary>
    private static void ApplyBookmarks(User user)
    {
        if (user.Bookmarks is { } list) AppServices.Bookmarks.ApplyServer(list);
    }

    /// <summary>Raised on the UI thread when anyone's progress may have changed, so cards and pages can redraw.</summary>
    public event Action? ProgressChanged;

    // ---- Live updates ----

    /// <summary>Raised on the UI thread when the server says a book changed (edited, new cover, new episode).</summary>
    public event Action<string>? ItemChanged;
    /// <summary>Raised on the UI thread when changes on the server call for pages to reload.</summary>
    public event Action<LiveTargets>? LiveRefresh;

    public void RaiseItemChanged(string itemId) => ItemChanged?.Invoke(itemId);
    public void RaiseLiveRefresh(LiveTargets targets)
    {
        if (targets.HasFlag(LiveTargets.Library)) LibraryVersion++;
        if (targets.HasFlag(LiveTargets.Lists)) ListsVersion++;
        LiveRefresh?.Invoke(targets);
    }

    /// <summary>
    /// Counts live changes to the library and to lists, so a page that wasn't showing when one
    /// arrived can tell it's out of date when it comes back.
    /// </summary>
    public int LibraryVersion { get; private set; }
    public int ListsVersion { get; private set; }

    public int VersionOf(LiveTargets targets) =>
        (targets.HasFlag(LiveTargets.Library) ? LibraryVersion : 0) + (targets.HasFlag(LiveTargets.Lists) ? ListsVersion : 0);

    /// <summary>One book's progress as the live connection sent it. Returns whether it was news.</summary>
    public bool ApplyLiveProgress(MediaProgress progress)
    {
        if (_progress.TryGetValue(progress.Key, out var old) && (progress.LastUpdate ?? 0) <= (old.LastUpdate ?? 0)) return false;
        _progress = new Dictionary<string, MediaProgress>(_progress) { [progress.Key] = progress };
        OnPropertyChanged(nameof(ProgressCount));
        ProgressChanged?.Invoke();
        return true;
    }

    /// <summary>Your whole account as the live connection sent it. Returns whether any progress changed.</summary>
    public bool ApplyLiveAccount(User user)
    {
        var before = _progress.ToDictionary(p => p.Key, p => p.Value.LastUpdate ?? 0);
        SetAccount(user);
        ApplyProgress(user.MediaProgress);
        ApplyBookmarks(user);
        var after = _progress.ToDictionary(p => p.Key, p => p.Value.LastUpdate ?? 0);
        return before.Count != after.Count || before.Any(p => !after.TryGetValue(p.Key, out var t) || t != p.Value);
    }

    /// <summary>Marks a book (or episode) finished or not, then reloads progress so every page agrees.</summary>
    public async Task SetFinishedAsync(string itemId, string? episodeId, bool finished)
    {
        await _api.SetFinishedAsync(itemId, episodeId, finished);
        await RefreshProgressAsync();
        RaiseLiveRefresh(LiveTargets.Home); // Continue Listening and the like change
    }

    /// <summary>Whether a book or episode has been taken off Continue Listening.</summary>
    public bool IsHiddenFromContinueListening(string itemId, string? episodeId = null) =>
        ServerProgress(itemId, episodeId)?.HideFromContinueListening == true;

    /// <summary>
    /// Takes a started book or episode off Continue Listening without touching its progress.
    /// Listening to it again brings it back (the server does that when the position changes).
    /// </summary>
    public async Task HideFromContinueListeningAsync(string itemId, string? episodeId = null)
    {
        await RefreshProgressAsync();
        if (ServerProgress(itemId, episodeId)?.Id is not { } id) return;
        await _api.HideFromContinueListeningAsync(id);
        await RefreshProgressAsync();
        RaiseLiveRefresh(LiveTargets.Home);
    }

    /// <summary>
    /// Forgets a book's progress, here and on the server. Not for what's loaded in the player:
    /// closing its session would save the position again.
    /// </summary>
    public async Task ResetProgressAsync(string itemId, string? episodeId = null)
    {
        if (AppServices.Player.IsCurrent(itemId, episodeId)) return;
        await RefreshProgressAsync();
        if (ServerProgress(itemId, episodeId)?.Id is { } id) await _api.DeleteProgressAsync(id);
        LocalProgress.Remove(itemId, episodeId);
        _progress = _progress.Where(p => p.Key != MediaProgress.KeyFor(itemId, episodeId)).ToDictionary(p => p.Key, p => p.Value);
        ProgressChanged?.Invoke();
        await RefreshProgressAsync();
        RaiseLiveRefresh(LiveTargets.Home);
    }

    /// <summary>How many books and episodes the server has progress for (shown while the app is young).</summary>
    public int ProgressCount => _progress.Count;

    /// <summary>Progress as the server last told us.</summary>
    public MediaProgress? ServerProgress(string itemId, string? episodeId = null) =>
        _progress.GetValueOrDefault(MediaProgress.KeyFor(itemId, episodeId));

    /// <summary>
    /// The newest known progress: the server's, unless this PC has a newer position it hasn't sent
    /// yet (listening while the server was away), so bars and Resume reflect it straight away.
    /// </summary>
    public MediaProgress? Progress(string itemId, string? episodeId = null)
    {
        var server = ServerProgress(itemId, episodeId);
        if (LocalProgress.Entry(itemId, episodeId) is not { Pending: true } local || local.UpdatedAt <= (server?.LastUpdate ?? 0))
            return server;
        return Merge(server, itemId, episodeId, local.CurrentTime, local.Duration, false, local.UpdatedAt);
    }

    /// <summary>Notes a position reached on this PC, so every card shows it before the server has it.</summary>
    public void UpdateLocalProgress(string itemId, string? episodeId, double currentTime, double duration, bool isFinished = false)
    {
        _progress[MediaProgress.KeyFor(itemId, episodeId)] =
            Merge(ServerProgress(itemId, episodeId), itemId, episodeId, currentTime, duration, isFinished, LocalProgressStore.NowMillis);
        ProgressChanged?.Invoke();
    }

    private static MediaProgress Merge(MediaProgress? old, string itemId, string? episodeId, double currentTime,
                                       double duration, bool isFinished, double updated) => new()
    {
        Id = old?.Id,
        LibraryItemId = itemId,
        EpisodeId = episodeId,
        Duration = duration,
        Progress = duration > 0 ? Math.Min(1, currentTime / duration) : 0,
        CurrentTime = currentTime,
        IsFinished = isFinished,
        LastUpdate = updated,
        HideFromContinueListening = old?.HideFromContinueListening,
        EbookLocation = old?.EbookLocation,
        EbookProgress = old?.EbookProgress,
    };

    // ---- Your place in e-books ----

    /// <summary>Debug aid: "--no-progress" never saves or sends a place, so trying the reader doesn't move yours.</summary>
    private static readonly bool NoProgress = Environment.GetCommandLineArgs().Contains("--no-progress");

    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _ebookSendTimer;

    /// <summary>Where to open a book's e-book: the newer of the server's place and this PC's.</summary>
    public (string Location, double Progress)? EbookStart(string itemId) =>
        AppServices.EbookPositions.StartPosition(ServerProgress(itemId), itemId);

    /// <summary>Saves your place on this PC at once, and on the server once you've stopped turning pages for a moment.</summary>
    public void SaveEbookPlace(string itemId, string location, double progress)
    {
        if (NoProgress) return;
        AppServices.EbookPositions.Save(itemId, location, progress, ServerProgress(itemId));
        if (_ebookSendTimer is null)
        {
            _ebookSendTimer = AppServices.UI.CreateTimer();
            _ebookSendTimer.Interval = TimeSpan.FromSeconds(3);
            _ebookSendTimer.IsRepeating = false;
            _ebookSendTimer.Tick += (_, _) => _ = FlushEbookPlacesAsync();
        }
        _ebookSendTimer.Stop();
        _ebookSendTimer.Start();
    }

    public async Task<bool> FlushEbookPlacesAsync()
    {
        if (!IsSignedIn) return false;
        var sent = await AppServices.EbookPositions.FlushPendingAsync(id => ServerProgress(id),
            (id, p) => id == "reader-test" ? Task.CompletedTask // the --reader-file test book isn't on the server
                                           : _api.UpdateEbookProgressAsync(id, p.Location, p.Progress));
        if (sent) Log.Info("Sent your place in an e-book");
        return sent;
    }

    /// <summary>Sends positions saved while the server was away, unless it has something newer.</summary>
    public async Task FlushPendingProgressAsync()
    {
        if (IsSignedIn && AppServices.EbookPositions.HasPending) await FlushEbookPlacesAsync();
        if (!IsSignedIn || !LocalProgress.HasPending) return;
        await RefreshProgressAsync();
        var sent = await LocalProgress.FlushPendingAsync((id, ep) => ServerProgress(id, ep),
            e => _api.UpdateProgressAsync(e.ItemId, e.EpisodeId, e.CurrentTime, e.Duration));
        if (sent)
        {
            Log.Info("Sent progress saved on this PC");
            await RefreshProgressAsync();
        }
    }
}
