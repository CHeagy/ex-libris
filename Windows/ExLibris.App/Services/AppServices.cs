using ExLibris.Core.Api;
using ExLibris.Core.Diagnostics;
using ExLibris.Core.Downloads;
using ExLibris.Core.Net;
using ExLibris.Core.Playback;
using ExLibris.Core.Storage;
using Microsoft.UI.Dispatching;

namespace ExLibris.App.Services;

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
    public static Lists Lists { get; private set; } = null!;
    public static Updater Updater { get; private set; } = null!;
    public static DispatcherQueue UI { get; private set; } = null!;

    public static void Start(DispatcherQueue ui)
    {
        UI = ui;
        AbsClient.ClientVersion = typeof(AppServices).Assembly.GetName().Version?.ToString(3) ?? "1.0";
        if (Helpers.TestHooks.Value("--data-root") is { Length: > 0 } root) AppPaths.Root = root;
        Settings = new Settings();
        var tokens = new PasswordVaultTokenStore();
        if (Settings.SingleAccountToMove is { } single)
        {
            AccountFiles.Move(AppPaths.SingleAccount, AppPaths.Account(single));
            AbsClient.MoveSingleSignIn(tokens, single);
            Settings.SingleAccountMoved();
            Log.Info("Moved the saved sign-in and its files to the first saved account");
        }
        var paths = AppPaths.Account(Settings.ActiveAccountId);
        Cache = new ResponseCache(paths.ResponseCacheFolder);
        Api = new AbsClient(Settings, tokens, Cache, new Connectivity());
        var localProgress = new LocalProgressStore(paths.LocalProgressFile);
        EbookPositions = new EbookPositions(paths.EbookPositionsFile, paths.EpubLocationsFolder);
        Bookmarks = new BookmarkStore(paths.BookmarksFile);
        State = new AppState(Api, Settings, Cache, localProgress);
        Downloads = new DownloadManager(Api, paths.DownloadsFolder, OnUI);
        Ebooks = new EbookFiles(Api, paths.EbooksFolder);
        Player = new Player(Api, State, localProgress, Settings, Downloads, ui);
        Live = new LiveUpdates(Api, State, Player, ui);
        Lists = new Lists(Api, State);
        Updater = new Updater(Settings);
        Preferences.WatchMeteredConnections();
        Downloads.ResumeIncomplete();
        State.ConnectionRestored += Downloads.ResumeIncomplete;
        State.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AppState.IsSignedIn) && !State.IsSignedIn) Player.Forget();
        };
    }

    public static void OnUI(Action action)
    {
        if (UI.HasThreadAccess) action();
        else UI.TryEnqueue(() => action());
    }
}
