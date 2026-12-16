using ExLibris.App.Services;
using ExLibris.App.Views;
using Microsoft.UI.Windowing;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;

namespace ExLibris.App;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "ExLibris.ico"));
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1200, 800));
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = 780;
            presenter.PreferredMinimumHeight = 520;
        }

        Preferences.ApplyAppearance(this);
        Taskbar.Attach(this);
        AppWindow.Closing += OnClosing;
        ShowCurrentPage();
        AppServices.State.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AppState.IsSignedIn)) ShowCurrentPage();
        };
    }

    private bool _closing;
    private bool _quitting;

    private async void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        var playing = AppServices.Player.IsPlaying;
        if (!_closing && !_quitting && (playing && Preferences.KeepPlayingInNotificationArea || Startup.IsOn))
        {
            // Keep playing, or (starting with Windows) stay ready: tuck the window away and leave an icon by the
            // clock to bring it back or quit.
            args.Cancel = true;
            AppWindow.Hide();
            TrayIcon.Show();
            Core.Diagnostics.Log.Info(playing ? "Window closed while playing; still playing in the notification area"
                                              : "Window closed; waiting in the notification area");
            return;
        }
        TrayIcon.Hide();
        MiniPlayer.Shutdown();
        if (_closing || !AppServices.Player.HasItem) return;
        args.Cancel = true;
        _closing = true;
        AppInstance.GetCurrent().UnregisterKey();
        AppWindow.Hide();
        await Task.WhenAny(AppServices.Player.StopAsync(wait: true), Task.Delay(TimeSpan.FromSeconds(5)));
        Close();
    }

    public void BringToFront()
    {
        if (_closing) return;
        TrayIcon.Hide();
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter) presenter.Restore();
        AppWindow.Show();
        Activate();
        SetForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(this));
    }

    public void Minimize()
    {
        // Not while it's hidden behind the notification area icon: minimizing would put it back on the taskbar.
        if (!_closing && AppWindow.IsVisible && AppWindow.Presenter is OverlappedPresenter presenter) presenter.Minimize();
    }

    /// <summary>Quits for real, even while playing (Quit in the notification area icon's menu).</summary>
    public void Quit()
    {
        _quitting = true;
        Close();
    }

    public void PrepareToQuit() => _quitting = true;

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr window);

    private void ShowCurrentPage()
    {
        var signedIn = AppServices.State.IsSignedIn;
        if (signedIn && Root.Content is ShellPage || !signedIn && Root.Content is LoginPage) return;
        Root.Content = signedIn ? new ShellPage() : new LoginPage();
    }
}
