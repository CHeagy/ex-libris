using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace ExLibris.App.Controls;

/// <summary>
/// Up to three covers stacked like books on a table: the first in front, the rest peeking out
/// behind, a little darker. Like CoverStack in BrowseViews.swift.
/// </summary>
public sealed partial class CoverStack : Grid
{
    public CoverStack()
    {
        SizeChanged += (_, _) => Arrange();
    }

    public static readonly DependencyProperty ItemIdsProperty = DependencyProperty.Register(
        nameof(ItemIds), typeof(IEnumerable<string>), typeof(CoverStack), new PropertyMetadata(null, (d, _) => ((CoverStack)d).Build()));

    public IEnumerable<string>? ItemIds
    {
        get => (IEnumerable<string>?)GetValue(ItemIdsProperty);
        set => SetValue(ItemIdsProperty, value);
    }

    private void Build()
    {
        Children.Clear();
        var ids = (ItemIds ?? []).Distinct().Take(3).ToList();
        if (ids.Count == 0)
        {
            Children.Add(new Border
            {
                CornerRadius = new CornerRadius(8),
                Background = (Brush)Application.Current.Resources["ControlFillColorSecondaryBrush"],
                Child = new FontIcon { Glyph = "\uE81E", FontSize = 28, Foreground = (Brush)Application.Current.Resources["TextFillColorTertiaryBrush"] },
            });
            return;
        }
        // Back to front, so the first book is drawn last, on top.
        for (var i = ids.Count - 1; i >= 0; i--)
        {
            Children.Add(new CoverView { ItemId = ids[i], Tag = i, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom });
            // Darken the books behind, as the Apple app does: a shade laid over each, the same size.
            if (i > 0)
                Children.Add(new Border
                {
                    Tag = i, CornerRadius = new CornerRadius(8), IsHitTestVisible = false,
                    HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom,
                    Background = new SolidColorBrush(ColorHelper.FromArgb((byte)(40 * i), 0, 0, 0)),
                });
        }
        Arrange();
    }

    private void Arrange()
    {
        var width = ActualWidth;
        if (width <= 0) return;
        var count = Children.OfType<CoverView>().Count();
        var step = width * 0.07;
        var side = width - step * Math.Max(count - 1, 0);
        foreach (var child in Children.OfType<FrameworkElement>())
        {
            if (child.Tag is not int index) continue;
            child.Width = side;
            child.Height = side;
            child.Margin = new Thickness(step * index, 0, 0, step * index);
        }
    }
}
