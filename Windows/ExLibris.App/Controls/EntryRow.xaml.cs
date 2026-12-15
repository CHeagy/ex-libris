using ExLibris.App.Services;
using ExLibris.Core.Api;
using ExLibris.Core.Text;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace ExLibris.App.Controls;

public sealed partial class EntryRow : UserControl
{
    private static readonly Brush FinishedBrush = new SolidColorBrush(ColorHelper.FromArgb(255, 0x3F, 0xB9, 0x50));

    public EntryRow()
    {
        InitializeComponent();
        Loaded += (_, _) => AppServices.State.ProgressChanged += Update;
        Unloaded += (_, _) => AppServices.State.ProgressChanged -= Update;
        ItemMenu.Attach(Root, () => Entry?.LibraryItem is { } item ? new MenuTarget(item, Entry.EpisodeId, Actions) : null);
        Root.KeyDown += OnRootKeyDown;
    }

    public static readonly DependencyProperty ActionsProperty = DependencyProperty.Register(
        nameof(Actions), typeof(ListRowActions), typeof(EntryRow), new PropertyMetadata(null));

    public ListRowActions? Actions
    {
        get => (ListRowActions?)GetValue(ActionsProperty);
        set => SetValue(ActionsProperty, value);
    }

    private void OnRootKeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        if (Actions is not { } actions) return;
        var alt = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Menu)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        Action? action = e.Key switch
        {
            Windows.System.VirtualKey.Up when alt => actions.MoveUp,
            Windows.System.VirtualKey.Down when alt => actions.MoveDown,
            Windows.System.VirtualKey.Delete when !alt => actions.Remove,
            _ => null,
        };
        if (action is null) return;
        e.Handled = true;
        action();
    }

    public void FocusRow() => Root.Focus(FocusState.Keyboard);

    public static readonly DependencyProperty EntryProperty = DependencyProperty.Register(
        nameof(Entry), typeof(PlaylistEntry), typeof(EntryRow), new PropertyMetadata(null, (d, _) => ((EntryRow)d).Update()));

    public PlaylistEntry? Entry
    {
        get => (PlaylistEntry?)GetValue(EntryProperty);
        set => SetValue(EntryProperty, value);
    }

    public static readonly DependencyProperty NumberProperty = DependencyProperty.Register(
        nameof(Number), typeof(int), typeof(EntryRow), new PropertyMetadata(0, (d, _) => ((EntryRow)d).Update()));

    public int Number
    {
        get => (int)GetValue(NumberProperty);
        set => SetValue(NumberProperty, value);
    }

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
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(Root, Helpers.Accessible.Join(
            Number > 0 ? NumberText.Text + "." : null, Label, entry.Title, entry.Subtitle, StatusText.Text));
    }

    private void OnClick(object sender, RoutedEventArgs e)
    {
        if (Entry?.LibraryItem is { } item) Navigation.OpenItem(item);
    }
}
