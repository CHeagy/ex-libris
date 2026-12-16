using ExLibris.App.Services;
using ExLibris.Core.Diagnostics;
using ExLibris.Core.Storage;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using Microsoft.Windows.AppNotifications;

namespace ExLibris.App;

public partial class App : Application
{
    private static App? _current;
    private static DispatcherQueue? _ui;
    private MainWindow? _window;

    public App()
    {
        InitializeComponent();
        _current = this;
        UnhandledException += (_, e) => Log.Error("Unhandled error", e.Exception, withStack: true);
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        _ui = DispatcherQueue.GetForCurrentThread();
        AppServices.Start(_ui);
        var commandLine = Environment.GetCommandLineArgs();
        var action = LaunchAction.Parse(commandLine);
        var notification = NotificationArguments(AppInstance.GetCurrent().GetActivatedEventArgs());
        // Started with Windows, or by a link that only controls playback: wait by the clock instead of opening.
        var quiet = AppServices.State.IsSignedIn && notification is null && IsQuiet(commandLine, action);
        Log.Info($"Launched, version {Core.Api.AbsClient.ClientVersion}, signed in: {AppServices.State.IsSignedIn}{(quiet ? ", in the background" : "")}");

        if (Helpers.TestHooks.Has("--spoil-token")) AppServices.Api.SpoilAccessTokenForTesting();

        Notifications.Start(_ui);
        _window = new MainWindow();
        if (quiet) TrayIcon.Show(hint: false);
        else _window.Activate();
        Helpers.Snapshot.ScheduleFromCommandLine(_window);

        AppServices.Updater.Start(DispatcherQueue.GetForCurrentThread());
        await AppServices.State.BootstrapAsync();
        Taskbar.RefreshJumpList();
        Commands.Run(action);
        if (notification is not null) Notifications.Invoked(notification);
        if (Helpers.TestHooks.Has("--mini") || Helpers.TestHooks.Value("--mini") is not null)
            await MiniPlayer.OpenForTestingAsync(Helpers.TestHooks.Value("--mini"));
    }

    /// <summary>
    /// Started with Windows, by the uninstaller's --quit, or by a link that only controls playback (or that isn't
    /// understood, which then does nothing at all).
    /// </summary>
    private static bool IsQuiet(IReadOnlyList<string> args, LaunchAction? action) =>
        args.Contains(Startup.BackgroundSwitch) || action is LaunchAction.Quit
        || LaunchAction.HasLink(args) && !LaunchAction.ShowsWindow(action);

    private static IDictionary<string, string>? NotificationArguments(AppActivationArguments activation) =>
        activation.Kind == ExtendedActivationKind.AppNotification ? (activation.Data as AppNotificationActivatedEventArgs)?.Arguments : null;

    /// <summary>Someone opened Ex Libris while it was running: from the Start menu, the jump list or a link.</summary>
    public static void OpenedAgain(string? arguments)
    {
        _ui?.TryEnqueue(() =>
        {
            var args = Taskbar.SplitCommandLine(arguments);
            var action = LaunchAction.Parse(args);
            if (action is null && LaunchAction.HasLink(args)) Log.Info("A shortcut link that isn't understood: ignored");
            if (!IsQuiet(args, action))
            {
                Log.Info("Opened again; showing this window");
                _current?._window?.BringToFront();
            }
            Commands.Run(action);
        });
    }

    /// <summary>A notification was selected while Ex Libris ran, but Windows started a second copy for it.</summary>
    public static void OpenedFromNotification(AppActivationArguments activation)
    {
        if (NotificationArguments(activation) is { } arguments) Notifications.Invoked(arguments);
        else BringToFront();
    }

    public static void BringToFront() => _ui?.TryEnqueue(() => _current?._window?.BringToFront());

    public static void MinimizeMainWindow() => _current?._window?.Minimize();

    public static void Quit() => _ui?.TryEnqueue(() => _current?._window?.Quit());

    /// <summary>The app is about to exit (for an update): closing mustn't turn into hiding by the clock.</summary>
    public static void PrepareToQuit() => _current?._window?.PrepareToQuit();

    public static Microsoft.UI.WindowId? MainWindowId => _current?._window?.AppWindow.Id;
}
