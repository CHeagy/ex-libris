using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace ExLibris.App.Controls;

/// <summary>
/// A 2×2 grid of the first four covers, or one cover for shorter lists. Like PlaylistArtwork in
/// BrowseViews.swift.
/// </summary>
public sealed partial class ListArtwork : Grid
{
    public ListArtwork()
    {
        CornerRadius = new CornerRadius(8);
        Background = (Brush)Application.Current.Resources["ControlFillColorSecondaryBrush"];
    }

    public static readonly DependencyProperty ItemIdsProperty = DependencyProperty.Register(
        nameof(ItemIds), typeof(IEnumerable<string>), typeof(ListArtwork), new PropertyMetadata(null, (d, _) => ((ListArtwork)d).Build()));

    public IEnumerable<string>? ItemIds
    {
        get => (IEnumerable<string>?)GetValue(ItemIdsProperty);
        set => SetValue(ItemIdsProperty, value);
    }

    private void Build()
    {
        var ids = (ItemIds ?? []).Distinct().Take(4).ToList();
        if (ids.Count >= 4)
        {
            var grid = new Grid { RowSpacing = 1, ColumnSpacing = 1 };
            grid.RowDefinitions.Add(new RowDefinition());
            grid.RowDefinitions.Add(new RowDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            for (var i = 0; i < 4; i++)
            {
                var cover = new CoverView { ItemId = ids[i], Corner = new CornerRadius(0) };
                Grid.SetRow(cover, i / 2);
                Grid.SetColumn(cover, i % 2);
                grid.Children.Add(cover);
            }
            Children.Clear();
            Children.Add(grid);
        }
        else if (ids.Count > 0)
        {
            Children.Clear();
            Children.Add(new CoverView { ItemId = ids[0], Corner = new CornerRadius(0) });
        }
        else
        {
            Children.Clear();
            Children.Add(new FontIcon { Glyph = "\uE8FD", FontSize = 28, Foreground = (Brush)Application.Current.Resources["TextFillColorTertiaryBrush"] });
        }
    }
}
