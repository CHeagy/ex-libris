using ExLibris.App.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace ExLibris.App.Controls;

/// <summary>The back arrow at the start of a page's title. Shown only while there's a page to go back to.</summary>
public sealed class BackButton : Button
{
    public BackButton()
    {
        Content = new FontIcon { Glyph = "", FontSize = 16 };
        Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        BorderThickness = new Thickness(0);
        Padding = new Thickness(8);
        Margin = new Thickness(-8, 0, 6, 0);
        VerticalAlignment = VerticalAlignment.Center;
        ToolTipService.SetToolTip(this, "Back (Alt+Left)");
        AutomationProperties.SetName(this, "Back");
        Click += (_, _) => Navigation.GoBack();
        Loaded += (_, _) =>
        {
            Navigation.CanGoBackChanged += Update;
            Update();
        };
        Unloaded += (_, _) => Navigation.CanGoBackChanged -= Update;
        Update();
    }

    private void Update() => Visibility = Navigation.CanGoBack ? Visibility.Visible : Visibility.Collapsed;
}
