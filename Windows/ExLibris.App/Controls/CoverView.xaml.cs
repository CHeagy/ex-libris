using ExLibris.App.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace ExLibris.App.Controls;

/// <summary>A book's cover in a rounded frame, with a placeholder until it arrives.</summary>
public sealed partial class CoverView : UserControl
{
    public CoverView()
    {
        InitializeComponent();
        Loaded += (_, _) => CoverLoader.Changed += OnCoverChanged;
        Unloaded += (_, _) => CoverLoader.Changed -= OnCoverChanged;
    }

    private void OnCoverChanged(string itemId)
    {
        if (itemId == ItemId) Load();
    }

    public static readonly DependencyProperty ItemIdProperty = DependencyProperty.Register(
        nameof(ItemId), typeof(string), typeof(CoverView), new PropertyMetadata(null, (d, _) => ((CoverView)d).Load()));

    public string? ItemId
    {
        get => (string?)GetValue(ItemIdProperty);
        set => SetValue(ItemIdProperty, value);
    }

    public static readonly DependencyProperty CornerProperty = DependencyProperty.Register(
        nameof(Corner), typeof(CornerRadius), typeof(CoverView), new PropertyMetadata(new CornerRadius(8)));

    public CornerRadius Corner
    {
        get => (CornerRadius)GetValue(CornerProperty);
        set => SetValue(CornerProperty, value);
    }

    private async void Load()
    {
        var id = ItemId;
        Show(id is null ? null : CoverLoader.Cached(id));
        if (id is null || CoverLoader.Cached(id) is not null) return;
        var art = await CoverLoader.GetAsync(id);
        // A recycled card may show another book by now.
        if (ItemId == id) Show(art);
    }

    private void Show(CoverArt? art)
    {
        Placeholder.Visibility = art is null ? Visibility.Visible : Visibility.Collapsed;
        if (art is null)
        {
            Art.Background = null;
            Shade.Visibility = Visibility.Collapsed;
            Picture.Source = null;
        }
        else if (art.IsSquare)
        {
            Art.Background = new ImageBrush { ImageSource = art.Image, Stretch = Stretch.UniformToFill };
            Shade.Visibility = Visibility.Collapsed;
            Picture.Source = null;
        }
        else
        {
            Art.Background = new ImageBrush { ImageSource = art.Backdrop, Stretch = Stretch.UniformToFill };
            Shade.Visibility = Visibility.Visible;
            Picture.Source = art.Image;
        }
    }
}
