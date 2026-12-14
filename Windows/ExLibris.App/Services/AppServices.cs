using ExLibris.Core.Api;
using ExLibris.Core.Downloads;
using ExLibris.Core.Net;
using ExLibris.Core.Playback;
using ExLibris.Core.Storage;
using Microsoft.UI.Dispatching;

namespace ExLibris.App.Services;

/// <summary>The app's long-lived objects, made once at launch.</summary>
public static class AppServices
{
    public static Settings Settings { get; private set; } = null!;
    public static ResponseCache Cache { get; private set; } = null!;
    public static AbsClient Api { get; private set; } = null!;
    public static AppState State { get; private set; } = null!;
    public static Player Player { get; private set; } = null!;
    public static DownloadManager Downloads { get; private set; } = null!;
    public static EbookFiles Ebooks { get; private set; } = null!;
    public static EbookPositions EbookPositions { get; private set; } = null!;
    public static BookmarkStore Bookmarks { get; private set; } = null!;
    public static LiveUpdates Live { get; private set; } = null!;
    public static Updater Updater { get; private set; } = null!;
    /// <summary>The UI thread's queue, for events that arrive on other threads.</summary>
    public static DispatcherQueue UI { get; private set; } = null!;

    public static void Start(DispatcherQueue ui)
    {
        UI = ui;
        AbsClient.ClientVersion = typeof(AppServices).Assembly.GetName().Version?.ToString(3) ?? "1.0";
        Settings = new Settings();
        Cache = new ResponseCache();
        Api = new AbsClient(Settings, new PasswordVaultTokenStore(), Cache, new Connectivity());
        var localProgress = new LocalProgressStore(AppPaths.LocalProgressFile);
        EbookPositions = new EbookPositions(AppPaths.EbookPositionsFile, AppPaths.EpubLocationsFolder);
        Bookmarks = new BookmarkStore(AppPaths.BookmarksFile);
        State = new AppState(Api, Settings, Cache, localProgress);
        Downloads = new DownloadManager(Api, AppPaths.DownloadsFolder, OnUI);
        Ebooks = new EbookFiles(Api, AppPaths.EbooksFolder);
        Player = new Player(Api, State, localProgress, Settings, Downloads, ui);
        Live = new LiveUpdates(Api, State, Player, ui);
        Updater = new Updater(Settings);
        Preferences.WatchMeteredConnections();
        Downloads.ResumeIncomplete();
        State.ConnectionRestored += Downloads.ResumeIncomplete;
        // Signed out (here or because the server refused the sign-in): stop without saving.
        State.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AppState.IsSignedIn) && !State.IsSignedIn) Player.Forget();
        };
    }

    /// <summary>Runs <paramref name="action"/> on the UI thread (at once if already there).</summary>
    public static void OnUI(Action action)
    {
        if (UI.HasThreadAccess) action();
        else UI.TryEnqueue(() => action());
    }
}
