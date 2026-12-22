using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using ExLibris.Core.Api;
using ExLibris.Core.Diagnostics;
using ExLibris.Core.Playback;
using ExLibris.Core.Storage;

namespace ExLibris.App.Services;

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
        LoadSavedAccount();
        if (IsSignedIn) Log.Info($"Started with {_progress.Count} saved positions");
        IsOnline = api.Connectivity.IsOnline;

        api.SignedOut += () => AppServices.OnUI(() =>
        {
            // The account stays saved, with its files: signing in to it again carries on where it was.
            IsSignedIn = false;
            LoadSavedAccount();
        });
        api.Connectivity.Changed += () => AppServices.OnUI(() => IsOnline = _api.Connectivity.IsOnline);
        api.Connectivity.Restored += () => AppServices.OnUI(() =>
        {
            ConnectionRestored?.Invoke();
            _ = FlushPendingProgressAsync();
            _ = BookmarkActions.FlushAsync();
        });
    }

    public LocalProgressStore LocalProgress { get; }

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

    public string ServerDisplay => _api.ServerUrl?.Host ?? "";

    public bool IsAdmin => AccountType is "admin" or "root";

    public string? AccountTypeLabel => AccountType switch
    {
        "root" => "Root",
        "admin" => "Admin",
        "guest" => "Guest",
        "user" => "User",
        _ => null,
    };

    public string AccountSummary =>
        AccountType is null or "user" ? Username ?? "" : $"{Username} ({AccountTypeLabel})";

    public string Initials => string.IsNullOrWhiteSpace(Username) ? "?" : Username.Trim()[..1].ToUpperInvariant();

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

    /// <summary>The saved accounts, in the order they were added.</summary>
    public IReadOnlyList<AccountInfo> Accounts => _settings.Accounts;

    public string? AccountId => _settings.ActiveAccountId;

    public IReadOnlyList<AccountInfo> OtherAccounts => [.. Accounts.Where(a => a.Id != AccountId)];

    private string? _returnTo;

    /// <summary>The account the sign-in page goes back to if it's cancelled; null when there's none.</summary>
    public string? SignInCancelTarget =>
        _returnTo is { } id && Accounts.Any(a => a.Id == id) ? id : OtherAccounts.FirstOrDefault()?.Id;

    /// <summary>Reads the active account's saved values and files, without asking the server.</summary>
    private void LoadSavedAccount()
    {
        UserId = null;
        Username = _settings.GetString(SettingKeys.Username);
        AccountType = _settings.GetString(SettingKeys.AccountType);
        MayUpdate = _settings.GetBool(SettingKeys.MayUpdate);
        MayUpload = _settings.GetBool(SettingKeys.MayUpload);
        MayDelete = _settings.GetBool(SettingKeys.MayDelete);
        MayDownload = _settings.GetBool(SettingKeys.MayDownload, fallback: true);
        SelectedLibraryId = _settings.GetString(SettingKeys.SelectedLibraryId);
        Libraries.Clear();
        _progress = [];
        if (_api.IsSignedIn)
        {
            SetLibraries(_api.CachedLibraries() ?? []);
            // Until the server answers (or if it can't be reached), start from the positions it last reported.
            ApplyProgress(ProgressSnapshot.Load(_cache, _api.ServerUrl), save: false);
        }
        else
        {
            OnPropertyChanged(nameof(ProgressCount));
            ProgressChanged?.Invoke();
        }
        OnPropertyChanged(nameof(SelectedLibrary));
        OnPropertyChanged(nameof(ServerDisplay));
    }

    /// <summary>Points every store of saved files at this account's own.</summary>
    private void OpenFiles(string? id)
    {
        var paths = AppPaths.Account(id);
        _cache.Open(paths.ResponseCacheFolder);
        LocalProgress.Open(paths.LocalProgressFile);
        AppServices.EbookPositions.Open(paths.EbookPositionsFile, paths.EpubLocationsFolder);
        AppServices.Bookmarks.Open(paths.BookmarksFile);
        AppServices.Downloads.Open(paths.DownloadsFolder);
        AppServices.Ebooks.Open(paths.EbooksFolder);
    }

    /// <summary>Stops what belongs to the account being left. Anything not yet sent stays in its files, and is sent
    /// when it's opened again.</summary>
    private static async Task LeaveAsync()
    {
        await AppServices.Player.StopAsync(wait: true);
        await AppServices.Downloads.StopAllAsync();
    }

    public async Task SwitchToAsync(string id)
    {
        if (id == AccountId && IsSignedIn) return;
        await LeaveAsync();
        _returnTo = null;
        _settings.ActivateAccount(id);
        _api.UseAccount(id);
        // Signed out and in again in one go: the window, the player, live updates and the taskbar start afresh.
        IsSignedIn = false;
        OpenFiles(id);
        LoadSavedAccount();
        IsSignedIn = _api.IsSignedIn;
        Log.Info($"Switched to another account ({(IsSignedIn ? "signed in" : "needs signing in")})");
        if (!IsSignedIn) return;
        AppServices.Downloads.ResumeIncomplete();
        await BootstrapAsync();
    }

    /// <summary>Shows the sign-in page for another account, keeping this one to go back to.</summary>
    public async Task BeginAddingAccountAsync()
    {
        await LeaveAsync();
        _returnTo = AccountId;
        _settings.ActivateAccount(null);
        _api.UseAccount(null);
        IsSignedIn = false;
        LoadSavedAccount();
        Log.Info("Adding an account");
    }

    public async Task CancelSignInAsync()
    {
        if (SignInCancelTarget is { } id) await SwitchToAsync(id);
    }

    public async Task SignInAsync(string server, string username, string password)
    {
        var previous = AccountId;
        _settings.RemoveAccount(Settings.SigningIn);
        _settings.ActivateAccount(Settings.SigningIn);
        _api.UseAccount(Settings.SigningIn);
        LoginResponse response;
        try
        {
            response = await _api.LoginAsync(server, username, password);
        }
        catch
        {
            _settings.RemoveAccount(Settings.SigningIn);
            _settings.ActivateAccount(previous);
            _api.UseAccount(previous);
            throw;
        }
        // The same server and user get the same account, and so their downloads, whenever they're signed in to.
        var id = Settings.AccountId(AbsClient.Display(_api.ServerUrl!), response.User.Username);
        _api.MoveSignIn(id);
        _settings.RenameAccount(Settings.SigningIn, id);
        _returnTo = null;
        await AppServices.Downloads.StopAllAsync();
        OpenFiles(id);
        LoadSavedAccount();
        SetAccount(response.User);
        ApplyProgress(response.User.MediaProgress);
        ApplyBookmarks(response.User);
        if (SelectedLibraryId is null && response.UserDefaultLibraryId is { } libraryId) SelectLibrary(libraryId);
        OnPropertyChanged(nameof(ServerDisplay));
        IsSignedIn = true;
        Log.Info($"Signed in as account {id} ({Accounts.Count} saved)");
        AppServices.Downloads.ResumeIncomplete();
        await LoadLibrariesAsync();
    }

    /// <summary>Signs out on the server and forgets this account and its files, except its downloads. Another saved
    /// account opens if there is one.</summary>
    public async Task SignOutAsync()
    {
        var id = AccountId;
        await _api.LogoutAsync();
        await AppServices.Downloads.StopAllAsync();
        IsSignedIn = false;
        if (id is not null)
        {
            _settings.RemoveAccount(id);
            AccountFiles.DeleteAllButDownloads(AppPaths.Account(id));
        }
        _settings.ActivateAccount(null);
        _api.UseAccount(null);
        OpenFiles(null);
        LoadSavedAccount();
        Log.Info("Signed out; the account's files are deleted except its downloads");
        if (Accounts.FirstOrDefault() is { } next) await SwitchToAsync(next.Id);
        else CoverLoader.Clear();
    }

    public async Task BootstrapAsync()
    {
        if (!IsSignedIn) return;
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
        }
        catch (Exception e)
        {
            Log.Error("Couldn't refresh the account", e);
        }
    }

    private void ApplyProgress(IEnumerable<MediaProgress> list, bool save = true)
    {
        var map = new Dictionary<string, MediaProgress>();
        foreach (var p in list)
            if (!map.TryGetValue(p.Key, out var old) || (p.LastUpdate ?? 0) > (old.LastUpdate ?? 0)) map[p.Key] = p;
        _progress = map;
        if (save) SaveProgressSnapshot();
        OnPropertyChanged(nameof(ProgressCount));
        ProgressChanged?.Invoke();
    }

    private void SaveProgressSnapshot()
    {
        if (IsSignedIn || _api.IsSignedIn) ProgressSnapshot.Save(_cache, _api.ServerUrl, _progress.Values);
    }

    private static void ApplyBookmarks(User user)
    {
        if (user.Bookmarks is { } list) AppServices.Bookmarks.ApplyServer(list);
    }

    public event Action? ProgressChanged;

    public event Action<string>? ItemChanged;
    public event Action<LiveTargets>? LiveRefresh;

    public void RaiseItemChanged(string itemId) => ItemChanged?.Invoke(itemId);
    public void RaiseLiveRefresh(LiveTargets targets)
    {
        if (targets.HasFlag(LiveTargets.Library)) LibraryVersion++;
        if (targets.HasFlag(LiveTargets.Lists)) ListsVersion++;
        LiveRefresh?.Invoke(targets);
    }

    public int LibraryVersion { get; private set; }
    public int ListsVersion { get; private set; }

    public int VersionOf(LiveTargets targets) =>
        (targets.HasFlag(LiveTargets.Library) ? LibraryVersion : 0) + (targets.HasFlag(LiveTargets.Lists) ? ListsVersion : 0);

    public bool ApplyLiveProgress(MediaProgress progress)
    {
        if (_progress.TryGetValue(progress.Key, out var old) && (progress.LastUpdate ?? 0) <= (old.LastUpdate ?? 0)) return false;
        _progress = new Dictionary<string, MediaProgress>(_progress) { [progress.Key] = progress };
        SaveProgressSnapshot();
        OnPropertyChanged(nameof(ProgressCount));
        ProgressChanged?.Invoke();
        return true;
    }

    public bool ApplyLiveAccount(User user)
    {
        var before = _progress.ToDictionary(p => p.Key, p => p.Value.LastUpdate ?? 0);
        SetAccount(user);
        ApplyProgress(user.MediaProgress);
        ApplyBookmarks(user);
        var after = _progress.ToDictionary(p => p.Key, p => p.Value.LastUpdate ?? 0);
        return before.Count != after.Count || before.Any(p => !after.TryGetValue(p.Key, out var t) || t != p.Value);
    }

    public async Task SetFinishedAsync(string itemId, string? episodeId, bool finished)
    {
        await _api.SetFinishedAsync(itemId, episodeId, finished);
        await RefreshProgressAsync();
        RaiseLiveRefresh(LiveTargets.Home);
    }

    public bool IsHiddenFromContinueListening(string itemId, string? episodeId = null) =>
        ServerProgress(itemId, episodeId)?.HideFromContinueListening == true;

    public async Task HideFromContinueListeningAsync(string itemId, string? episodeId = null)
    {
        await RefreshProgressAsync();
        if (ServerProgress(itemId, episodeId)?.Id is not { } id) return;
        await _api.HideFromContinueListeningAsync(id);
        await RefreshProgressAsync();
        RaiseLiveRefresh(LiveTargets.Home);
    }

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

    public int ProgressCount => _progress.Count;

    public MediaProgress? ServerProgress(string itemId, string? episodeId = null) =>
        _progress.GetValueOrDefault(MediaProgress.KeyFor(itemId, episodeId));

    public MediaProgress? Progress(string itemId, string? episodeId = null)
    {
        var server = ServerProgress(itemId, episodeId);
        if (LocalProgress.Entry(itemId, episodeId) is not { Pending: true } local || local.UpdatedAt <= (server?.LastUpdate ?? 0))
            return server;
        return Merge(server, itemId, episodeId, local.CurrentTime, local.Duration, false, local.UpdatedAt);
    }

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

    private static readonly bool NoProgress = Helpers.TestHooks.Has("--no-progress");

    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _ebookSendTimer;

    public (string Location, double Progress)? EbookStart(string itemId) =>
        AppServices.EbookPositions.StartPosition(ServerProgress(itemId), itemId);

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
            (id, p) => id == "reader-test" ? Task.CompletedTask
                                           : _api.UpdateEbookProgressAsync(id, p.Location, p.Progress));
        if (sent) Log.Info("Sent your place in an e-book");
        return sent;
    }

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
