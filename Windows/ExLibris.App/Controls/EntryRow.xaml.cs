using ExLibris.App.Services;
using ExLibris.Core.Api;
using ExLibris.Core.Text;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace ExLibris.App.Controls;

/// <summary>
/// A row for a book or episode: its place in the list, cover, title, and Finished, time left or
/// length. Like SeriesBookRow and PlaylistEntryRow in the Apple apps.
/// </summary>
public sealed partial class EntryRow : UserControl
{
    private static readonly Brush FinishedBrush = new SolidColorBrush(ColorHelper.FromArgb(255, 0x3F, 0xB9, 0x50));

    public EntryRow()
    {
        InitializeComponent();
        Loaded += (_, _) => AppServices.State.ProgressChanged += Update;
        Unloaded += (_, _) => AppServices.State.ProgressChanged -= Update;
        ItemMenu.Attach(Root, () => Entry?.LibraryItem is { } item ? new MenuTarget(item, Entry.EpisodeId) : null);
    }

    public static readonly DependencyProperty EntryProperty = DependencyProperty.Register(
        nameof(Entry), typeof(PlaylistEntry), typeof(EntryRow), new PropertyMetadata(null, (d, _) => ((EntryRow)d).Update()));

    public PlaylistEntry? Entry
    {
        get => (PlaylistEntry?)GetValue(EntryProperty);
        set => SetValue(EntryProperty, value);
    }

    /// <summary>Its place in the list; 0 leaves the number out.</summary>
    public static readonly DependencyProperty NumberProperty = DependencyProperty.Register(
        nameof(Number), typeof(int), typeof(EntryRow), new PropertyMetadata(0, (d, _) => ((EntryRow)d).Update()));

    public int Number
    {
        get => (int)GetValue(NumberProperty);
        set => SetValue(NumberProperty, value);
    }

    /// <summary>A small line above the title, such as "Book 2".</summary>
    public static readonly DependencyProperty LabelProperty = DependencyProperty.Register(
        nameof(Label), typeof(string), typeof(EntryRow), new PropertyMetadata(null, (d, _) => ((EntryRow)d).Update()));

    public string? Label
    {
        get => (string?)GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    private void Update()
    {
        if (Entry is not { } entry) return;
        NumberText.Text = Number > 0 ? Number.ToString(System.Globalization.CultureInfo.CurrentCulture) : "";
        NumberText.Visibility = Number > 0 ? Visibility.Visible : Visibility.Collapsed;
        Cover.ItemId = entry.LibraryItemId;
        LabelText.Text = Label ?? "";
        LabelText.Visibility = string.IsNullOrEmpty(Label) ? Visibility.Collapsed : Visibility.Visible;
        TitleText.Text = entry.Title;
        SubtitleText.Text = entry.Subtitle ?? "";
        SubtitleText.Visibility = string.IsNullOrEmpty(entry.Subtitle) ? Visibility.Collapsed : Visibility.Visible;
        ToolTipService.SetToolTip(Root, entry.Title);

        var progress = AppServices.State.Progress(entry.LibraryItemId, entry.EpisodeId);
        StatusText.ClearValue(TextBlock.ForegroundProperty);
        if (progress?.IsFinished == true)
        {
            StatusText.Text = "Finished";
            StatusText.Foreground = FinishedBrush;
        }
        else if (progress is { CurrentTime: > 0 } && entry.Duration is { } total)
            StatusText.Text = $"{TextFormat.ShortDuration(Math.Max(0, total - progress.CurrentTime))} left";
        else
            StatusText.Text = TextFormat.ShortDuration(entry.Duration ?? 0);
    }

    private void OnClick(object sender, RoutedEventArgs e)
    {
        // Episodes will play from here once playback arrives (step 4); books open their page.
        if (Entry?.LibraryItem is { } item) Navigation.OpenItem(item);
    }
}
