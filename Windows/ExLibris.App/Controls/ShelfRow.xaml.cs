using ExLibris.Core.Api;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ExLibris.App.Controls;

public sealed partial class ShelfRow : UserControl
{
    public ShelfRow()
    {
        InitializeComponent();
        Scroller.SizeChanged += (_, _) => UpdateArrows();
        Items.SizeChanged += (_, _) => UpdateArrows();
    }

    public static readonly DependencyProperty ShelfProperty = DependencyProperty.Register(
        nameof(Shelf), typeof(HomeShelf), typeof(ShelfRow), new PropertyMetadata(null, (d, _) => ((ShelfRow)d).Update()));

    public HomeShelf? Shelf
    {
        get => (HomeShelf?)GetValue(ShelfProperty);
        set => SetValue(ShelfProperty, value);
    }

    private void Update()
    {
        LabelText.Text = Shelf?.Label ?? "";
        Items.ItemsSource = Shelf?.Items;
        Scroller.ChangeView(0, null, null, disableAnimation: true);
        UpdateArrows();
    }

    // A mouse wheel scrolls the page, not the row, so the arrows page along it.
    private void OnBack(object sender, RoutedEventArgs e) => Page(-1);
    private void OnForward(object sender, RoutedEventArgs e) => Page(1);

    private void Page(int direction)
    {
        var step = Math.Max(160, Scroller.ViewportWidth - 160);
        Scroller.ChangeView(Math.Clamp(Scroller.HorizontalOffset + direction * step, 0, Scroller.ScrollableWidth), null, null);
    }

    private void OnViewChanged(object? sender, ScrollViewerViewChangedEventArgs e) => UpdateArrows();

    private void UpdateArrows()
    {
        var scrollable = Scroller.ScrollableWidth > 1;
        BackButton.Visibility = ForwardButton.Visibility = scrollable ? Visibility.Visible : Visibility.Collapsed;
        BackButton.IsEnabled = Scroller.HorizontalOffset > 1;
        ForwardButton.IsEnabled = Scroller.HorizontalOffset < Scroller.ScrollableWidth - 1;
    }
}
