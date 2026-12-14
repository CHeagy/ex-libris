using ExLibris.App.Services;
using ExLibris.App.Views;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;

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
        AppWindow.Closing += OnClosing;
        ShowCurrentPage();
        AppServices.State.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AppState.IsSignedIn)) ShowCurrentPage();
        };
    }

    private bool _closing;

    /// <summary>Closing while something plays: save your place first (a few seconds at most), then close.</summary>
    private async void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_closing || !AppServices.Player.HasItem) return;
        args.Cancel = true;
        _closing = true;
        AppWindow.Hide();
        await Task.WhenAny(AppServices.Player.StopAsync(wait: true), Task.Delay(TimeSpan.FromSeconds(5)));
        Close();
    }

    private void ShowCurrentPage()
    {
        var signedIn = AppServices.State.IsSignedIn;
        if (signedIn && Root.Content is ShellPage || !signedIn && Root.Content is LoginPage) return;
        Root.Content = signedIn ? new ShellPage() : new LoginPage();
    }
}
