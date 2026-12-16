using ExLibris.App.Services;
using ExLibris.Core.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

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
        Log.Info($"Launched, version {Core.Api.AbsClient.ClientVersion}, signed in: {AppServices.State.IsSignedIn}");

        if (Helpers.TestHooks.Has("--spoil-token")) AppServices.Api.SpoilAccessTokenForTesting();

        _window = new MainWindow();
        _window.Activate();
        Helpers.Snapshot.ScheduleFromCommandLine(_window);

        AppServices.Updater.Start(DispatcherQueue.GetForCurrentThread());
        await AppServices.State.BootstrapAsync();
        Taskbar.RefreshJumpList();
        Taskbar.Run(Core.Storage.LaunchAction.Parse(Environment.GetCommandLineArgs()));
        if (Helpers.TestHooks.Has("--mini") || Helpers.TestHooks.Value("--mini") is not null)
            await MiniPlayer.OpenForTestingAsync(Helpers.TestHooks.Value("--mini"));
    }

    /// <summary>Someone opened Ex Libris while it was running, perhaps from the jump list.</summary>
    public static void OpenedAgain(string? arguments)
    {
        Log.Info("Opened again; showing this window");
        BringToFront();
        _ui?.TryEnqueue(() =>
        {
            var action = Core.Storage.LaunchAction.Parse(Taskbar.SplitCommandLine(arguments));
            if (action is not null) Log.Info("Opened again with a jump list action");
            Taskbar.Run(action);
        });
    }

    public static void BringToFront() => _ui?.TryEnqueue(() => _current?._window?.BringToFront());

    public static void MinimizeMainWindow() => _current?._window?.Minimize();

    public static void Quit() => _ui?.TryEnqueue(() => _current?._window?.Quit());

    public static Microsoft.UI.WindowId? MainWindowId => _current?._window?.AppWindow.Id;
}
