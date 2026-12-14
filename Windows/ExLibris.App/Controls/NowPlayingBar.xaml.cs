using System.ComponentModel;
using ExLibris.App.Services;
using ExLibris.Core.Diagnostics;
using ExLibris.Core.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace ExLibris.App.Controls;

/// <summary>One line of the chapters list.</summary>
public sealed record ChapterChoice(int Index, string Number, string Title, string Length, double Start);

/// <summary>
/// What's playing, along the bottom of the window: cover and title (click for the book), play/pause,
/// skips, chapters, the scrubber for the current chapter, speed, sleep timer and stop.
/// </summary>
public sealed partial class NowPlayingBar : UserControl
{
    public Player Player { get; } = AppServices.Player;

    /// <summary>The scrubber is being dragged: don't move it, and seek only on release.</summary>
    private bool _dragging;
    /// <summary>The scrubber is being moved by the player, not by you.</summary>
    private bool _updating;
    private double _dragSpanStart;

    public NowPlayingBar()
    {
        InitializeComponent();
        Scrubber.ThumbToolTipValueConverter = new ClockConverter();
        Scrubber.AddHandler(PointerPressedEvent, new PointerEventHandler((_, _) =>
        {
            _dragging = true;
            _dragSpanStart = Player.SpanStart;
        }), handledEventsToo: true);
        Scrubber.AddHandler(PointerReleasedEvent, new PointerEventHandler((_, _) => EndDrag()), handledEventsToo: true);
        Scrubber.AddHandler(PointerCaptureLostEvent, new PointerEventHandler((_, _) => EndDrag()), handledEventsToo: true);

        Loaded += (_, _) =>
        {
            Player.PropertyChanged += OnPlayerChanged;
            UpdatePlayButton();
            UpdateScrubber();
            UpdateSkipButtons();
            Preferences.Changed += OnPreferenceChanged;
        };
        Unloaded += (_, _) =>
        {
            Player.PropertyChanged -= OnPlayerChanged;
            Preferences.Changed -= OnPreferenceChanged;
        };
    }

    private void OnPreferenceChanged(string key) => UpdateSkipButtons();

    /// <summary>The skip buttons show (and say in their tips) how far they go, as set in Settings.</summary>
    private void UpdateSkipButtons()
    {
        var back = (int)Player.SkipBackSeconds;
        var forward = (int)Player.SkipForwardSeconds;
        SkipBackText.Text = back.ToString();
        SkipForwardText.Text = forward.ToString();
        ToolTipService.SetToolTip(SkipBackButton, $"Back {back} seconds");
        ToolTipService.SetToolTip(SkipForwardButton, $"Forward {forward} seconds");
    }

    private void OnPlayerChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(Player.IsPlaying):
                UpdatePlayButton();
                break;
            case nameof(Player.CurrentTime):
            case nameof(Player.Current):
                UpdateScrubber();
                break;
        }
    }

    private void UpdatePlayButton()
    {
        PlayGlyph.Glyph = Player.IsPlaying ? "" : "";
        var label = Player.IsPlaying ? "Pause" : "Play";
        ToolTipService.SetToolTip(PlayButton, label);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(PlayButton, label);
    }

    private void UpdateScrubber()
    {
        if (_dragging) return;
        _updating = true;
        Scrubber.Maximum = Math.Max(1, Player.SpanLength);
        Scrubber.Value = Player.SpanPosition;
        _updating = false;
    }

    private void OnScrubberChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_updating) return;
        if (_dragging)
        {
            ElapsedText.Text = TextFormat.Clock(e.NewValue); // show where you'll land
            return;
        }
        // Arrow keys and the like: move straight away.
        Player.Seek(Player.SpanStart + e.NewValue);
    }

    private void EndDrag()
    {
        if (!_dragging) return;
        _dragging = false;
        Player.Seek(_dragSpanStart + Scrubber.Value);
    }

    public Brush SleepIconBrush(bool on) =>
        (Brush)Application.Current.Resources[on ? "AccentTextFillColorPrimaryBrush" : "TextFillColorPrimaryBrush"];

    private void OnPlayPause(object sender, RoutedEventArgs e) => Player.TogglePlayPause();
    private void OnSkipBack(object sender, RoutedEventArgs e) => Player.SkipBack();
    private void OnSkipForward(object sender, RoutedEventArgs e) => Player.SkipForward();
    private void OnPreviousChapter(object sender, RoutedEventArgs e) => Player.PreviousChapter();
    private void OnNextChapter(object sender, RoutedEventArgs e) => Player.NextChapter();
    private void OnStop(object sender, RoutedEventArgs e) => _ = Player.StopAsync();
    private void OnErrorClosed(InfoBar sender, InfoBarClosedEventArgs args) => Player.ErrorMessage = null;

    private async void OnOpenBook(object sender, RoutedEventArgs e)
    {
        if (Player.Current is not { } current) return;
        try
        {
            Navigation.OpenItem(await AppServices.Api.ItemAsync(current.ItemId));
        }
        catch (Exception ex)
        {
            Log.Error("Couldn't open the playing book", ex);
        }
    }

    private void OnSpeedMenuOpening(object? sender, object e)
    {
        SpeedMenu.Items.Clear();
        foreach (var rate in Player.Rates)
        {
            var item = new RadioMenuFlyoutItem
            {
                Text = $"{rate:0.##}×",
                GroupName = "speed",
                IsChecked = Math.Abs(rate - Player.Rate) < 0.001,
            };
            item.Click += (_, _) => Player.SetRate(rate);
            SpeedMenu.Items.Add(item);
        }
    }

    private void OnSleepMenuOpening(object? sender, object e)
    {
        SleepMenu.Items.Clear();
        if (Player.HasSleepTimer)
        {
            var off = new MenuFlyoutItem { Text = "Turn Off Timer" };
            off.Click += (_, _) => Player.SetSleepTimer(null);
            SleepMenu.Items.Add(off);
            SleepMenu.Items.Add(new MenuFlyoutSeparator());
        }
        foreach (var minutes in new[] { 5, 10, 15, 30, 45, 60 })
        {
            var item = new MenuFlyoutItem { Text = minutes == 60 ? "1 hour" : $"{minutes} minutes" };
            item.Click += (_, _) => Player.SetSleepTimer(minutes);
            SleepMenu.Items.Add(item);
        }
        if (Player.CurrentChapter is not null)
        {
            var end = new MenuFlyoutItem { Text = "End of chapter" };
            end.Click += (_, _) => Player.SetSleepTimerEndOfChapter();
            SleepMenu.Items.Add(end);
        }
    }

    private void OnChaptersOpening(object? sender, object e)
    {
        var chapters = Player.Chapters;
        ChapterList.ItemsSource = chapters
            .Select((c, i) => new ChapterChoice(i, (i + 1).ToString(),
                Player.ChapterName(c.Title, i), TextFormat.Clock(c.Length), c.Start))
            .ToList();
        ChapterList.SelectedIndex = Player.ChapterIndex ?? -1;
    }

    private void OnChaptersOpened(object? sender, object e)
    {
        if (ChapterList.SelectedItem is { } current) ChapterList.ScrollIntoView(current, ScrollIntoViewAlignment.Leading);
    }

    private void OnChapterClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not ChapterChoice choice) return;
        ChaptersFlyout.Hide();
        Player.Seek(choice.Start);
        if (!Player.IsPlaying) Player.Resume();
    }

    /// <summary>The scrubber's tooltip: "12:34" rather than a number of seconds.</summary>
    private sealed partial class ClockConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language) =>
            TextFormat.Clock(value is double d ? d : 0);

        public object ConvertBack(object value, Type targetType, object parameter, string language) =>
            throw new NotSupportedException();
    }
}
