using System.ComponentModel;
using System.Globalization;
using ExLibris.App.Controls;
using ExLibris.App.Helpers;
using ExLibris.Core.Diagnostics;
using ExLibris.Core.Storage;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;

namespace ExLibris.App.Services;

/// <summary>
/// A small window that stays above other windows, for controlling playback while working in other apps.
/// Opening it minimizes the main window; going back (or closing it) brings the main window back.
/// It is made once and hidden between uses.
/// </summary>
public static class MiniPlayer
{
    private const double Width = 360;
    private const double Margin = 16;

    private static Window? _window;
    private static MiniPlayerView? _view;
    private static bool _shuttingDown;

    public static bool IsOpen => _window?.AppWindow.IsVisible == true;

    public static void Toggle()
    {
        if (IsOpen) Close(showMain: true);
        else Open();
    }

    public static void Open()
    {
        if (_shuttingDown || !AppServices.Player.HasItem) return;
        var window = _window ??= Create();
        window.AppWindow.Show();
        window.Activate();
        FitToContent();
        if (_view is { IsLoaded: true } view) view.FocusPlayButton();
        else if (_view is { } pending) pending.Loaded += (_, _) => pending.FocusPlayButton();
        App.MinimizeMainWindow();
        Log.Info("Mini player opened");
    }

    public static void Close(bool showMain)
    {
        if (_window is { } window && window.AppWindow.IsVisible)
        {
            SavePosition(window.AppWindow);
            window.AppWindow.Hide();
            Log.Info("Mini player closed");
        }
        if (showMain) App.BringToFront();
    }

    /// <summary>The app is quitting: close the window for good, or it would keep the app running.</summary>
    public static void Shutdown()
    {
        _shuttingDown = true;
        if (_window is { } window)
        {
            if (window.AppWindow.IsVisible) SavePosition(window.AppWindow);
            window.Close();
        }
        _window = null;
    }

    private static Window Create()
    {
        _view = new MiniPlayerView();
        var window = new Window { Content = _view, SystemBackdrop = new MicaBackdrop(), Title = "Ex Libris mini player" };
        window.ExtendsContentIntoTitleBar = true;
        window.SetTitleBar(_view.DragArea);
        var app = window.AppWindow;
        app.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "ExLibris.ico"));
        if (app.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsAlwaysOnTop = true;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.IsResizable = false;
        }
        Preferences.ApplyAppearance(window);
        app.Closing += (_, e) =>
        {
            if (_shuttingDown) return;
            e.Cancel = true;
            Close(showMain: true);
        };
        _view.SizeChanged += (_, _) => FitToContent();
        AppServices.Player.PropertyChanged += OnPlayerChanged;
        ResizeAndPlace(app, Width, 190, Scale(window));
        return window;
    }

    private static void OnPlayerChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Nothing left to control: go back to the full window.
        if (e.PropertyName == nameof(Player.Current) && !AppServices.Player.HasItem && IsOpen) Close(showMain: true);
    }

    private static double Scale(Window window)
    {
        var dpi = ShellInterop.GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(window));
        return dpi > 0 ? dpi / 96.0 : 1;
    }

    /// <summary>Makes the window as tall as its contents need (more with larger text), keeping it where it is.</summary>
    private static void FitToContent()
    {
        if (_window is not { } window || _view is null || !_view.IsLoaded) return;
        _view.Measure(new Windows.Foundation.Size(Width, double.PositiveInfinity));
        var height = Math.Ceiling(_view.DesiredSize.Height);
        var scale = Scale(window);
        var size = new SizeInt32((int)Math.Round(Width * scale), (int)Math.Round(height * scale));
        if (height <= 0 || window.AppWindow.ClientSize.Equals(size)) return;
        var bottomRight = new PointInt32(window.AppWindow.Position.X + window.AppWindow.Size.Width,
            window.AppWindow.Position.Y + window.AppWindow.Size.Height);
        window.AppWindow.ResizeClient(size);
        // Grow upwards when it sits against the bottom of the screen, as it does at first.
        var area = DisplayArea.GetFromPoint(window.AppWindow.Position, DisplayAreaFallback.Nearest).WorkArea;
        if (bottomRight.Y >= area.Y + area.Height - (int)(Margin * scale) - 1)
            window.AppWindow.Move(Clamp(new PointInt32(window.AppWindow.Position.X, bottomRight.Y - window.AppWindow.Size.Height), window.AppWindow.Size, area));
    }

    private static void ResizeAndPlace(AppWindow app, double width, double height, double scale)
    {
        app.ResizeClient(new SizeInt32((int)Math.Round(width * scale), (int)Math.Round(height * scale)));
        var size = app.Size;
        if (SavedPosition() is { } saved &&
            DisplayArea.GetFromPoint(saved, DisplayAreaFallback.None) is { } savedArea)
        {
            app.Move(Clamp(saved, size, savedArea.WorkArea));
            return;
        }
        var area = (App.MainWindowId is { } id
            ? DisplayArea.GetFromWindowId(id, DisplayAreaFallback.Primary)
            : DisplayArea.Primary).WorkArea;
        var margin = (int)(Margin * scale);
        app.Move(new PointInt32(area.X + area.Width - size.Width - margin, area.Y + area.Height - size.Height - margin));
    }

    private static PointInt32 Clamp(PointInt32 point, SizeInt32 size, RectInt32 area) => new(
        Math.Clamp(point.X, area.X, Math.Max(area.X, area.X + area.Width - size.Width)),
        Math.Clamp(point.Y, area.Y, Math.Max(area.Y, area.Y + area.Height - size.Height)));

    private static PointInt32? SavedPosition()
    {
        var parts = AppServices.Settings.GetString(SettingKeys.MiniPlayerPosition)?.Split(',');
        return parts is [var x, var y] &&
               int.TryParse(x, NumberStyles.Integer, CultureInfo.InvariantCulture, out var left) &&
               int.TryParse(y, NumberStyles.Integer, CultureInfo.InvariantCulture, out var top)
            ? new PointInt32(left, top)
            : null;
    }

    private static void SavePosition(AppWindow app) =>
        AppServices.Settings.Set(SettingKeys.MiniPlayerPosition,
            string.Create(CultureInfo.InvariantCulture, $"{app.Position.X},{app.Position.Y}"));

    /// <summary>
    /// Test hook (--mini, or --mini=file.png to also save a picture of it): opens the mini player once
    /// something is playing.
    /// </summary>
    public static async Task OpenForTestingAsync(string? picture)
    {
        for (var i = 0; i < 40 && !AppServices.Player.HasItem; i++) await Task.Delay(250);
        Open();
        if (string.IsNullOrEmpty(picture) || _window is null) return;
        await Task.Delay(TimeSpan.FromSeconds(3));
        try { await Snapshot.SaveAsync(_window, picture); Log.Info($"Mini player picture saved to {picture}"); }
        catch (Exception e) { Log.Error("Mini player picture failed", e); }
    }
}
