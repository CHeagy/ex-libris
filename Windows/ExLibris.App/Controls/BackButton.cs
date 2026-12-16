using ExLibris.App.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace ExLibris.App.Controls;

/// <summary>The back arrow at the top left of the page area, level with the menu button. Shown only while there's a page to go back to.</summary>
public sealed class BackButton : Button
{
    public BackButton()
    {
        Content = new FontIcon { Glyph = "", FontSize = 16 };
        Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        BorderThickness = new Thickness(0);
        Width = 40;
        Height = 36;
        Padding = new Thickness(0);
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Top;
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
