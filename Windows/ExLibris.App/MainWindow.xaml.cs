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

    private async void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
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
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter) presenter.Restore();
        AppWindow.Show();
        Activate();
        SetForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(this));
    }

    public void Minimize()
    {
        if (!_closing && AppWindow.Presenter is OverlappedPresenter presenter) presenter.Minimize();
    }

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr window);

    private void ShowCurrentPage()
    {
        var signedIn = AppServices.State.IsSignedIn;
        if (signedIn && Root.Content is ShellPage || !signedIn && Root.Content is LoginPage) return;
        Root.Content = signedIn ? new ShellPage() : new LoginPage();
    }
}
