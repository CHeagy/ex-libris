using ExLibris.App.Services;
using ExLibris.Core.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace ExLibris.App.Controls;

/// <summary>An author's photo in a circle, or their initials when there's none. Like AuthorPhoto in ImageCache.swift.</summary>
public sealed partial class AuthorPhoto : Grid
{
    private readonly Ellipse _photo = new();
    private readonly TextBlock _initials = new()
    {
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
    };

    public AuthorPhoto()
    {
        Children.Add(new Ellipse { Fill = (Brush)Application.Current.Resources["ControlFillColorSecondaryBrush"] });
        _initials.Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"];
        Children.Add(_initials);
        Children.Add(_photo);
        SizeChanged += (_, e) => _initials.FontSize = Math.Max(12, e.NewSize.Width * 0.26);
    }

    public static readonly DependencyProperty AuthorIdProperty = DependencyProperty.Register(
        nameof(AuthorId), typeof(string), typeof(AuthorPhoto), new PropertyMetadata(null, (d, _) => ((AuthorPhoto)d).Load()));

    public string? AuthorId
    {
        get => (string?)GetValue(AuthorIdProperty);
        set => SetValue(AuthorIdProperty, value);
    }

    public static readonly DependencyProperty AuthorNameProperty = DependencyProperty.Register(
        nameof(AuthorName), typeof(string), typeof(AuthorPhoto), new PropertyMetadata("", (d, e) => ((AuthorPhoto)d)._initials.Text = TextFormat.Initials((string?)e.NewValue ?? "")));

    public string AuthorName
    {
        get => (string)GetValue(AuthorNameProperty);
        set => SetValue(AuthorNameProperty, value);
    }

    /// <summary>False when the server says there's no photo: skips the request and shows initials.</summary>
    public static readonly DependencyProperty HasImageProperty = DependencyProperty.Register(
        nameof(HasImage), typeof(bool), typeof(AuthorPhoto), new PropertyMetadata(true, (d, _) => ((AuthorPhoto)d).Load()));

    public bool HasImage
    {
        get => (bool)GetValue(HasImageProperty);
        set => SetValue(HasImageProperty, value);
    }

    private async void Load()
    {
        var id = AuthorId;
        _photo.Fill = null;
        if (id is null || !HasImage) return;
        var art = CoverLoader.Cached(CoverLoader.AuthorKey(id)) ?? await CoverLoader.GetAuthorAsync(id);
        if (AuthorId == id && HasImage && art is not null)
            _photo.Fill = new ImageBrush { ImageSource = art.Image, Stretch = Stretch.UniformToFill };
    }
}
