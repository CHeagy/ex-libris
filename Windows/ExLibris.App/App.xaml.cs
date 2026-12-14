using ExLibris.App.Services;
using ExLibris.Core.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace ExLibris.App;

public partial class App : Application
{
    private MainWindow? _window;

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) => Log.Error("Unhandled error", e.Exception, withStack: true);
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        AppServices.Start(DispatcherQueue.GetForCurrentThread());
        Log.Info($"Launched, version {Core.Api.AbsClient.ClientVersion}, signed in: {AppServices.State.IsSignedIn}");

        if (Environment.GetCommandLineArgs().Contains("--spoil-token")) AppServices.Api.SpoilAccessTokenForTesting();

        _window = new MainWindow();
        _window.Activate();
        Helpers.Snapshot.ScheduleFromCommandLine(_window);

        AppServices.Updater.Start(DispatcherQueue.GetForCurrentThread());
        await AppServices.State.BootstrapAsync();
    }
}
