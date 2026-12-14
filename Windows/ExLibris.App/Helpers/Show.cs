using Microsoft.UI.Xaml;

namespace ExLibris.App.Helpers;

/// <summary>Little functions for x:Bind in XAML.</summary>
public static class Show
{
    public static Visibility If(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
    public static Visibility Unless(bool value) => value ? Visibility.Collapsed : Visibility.Visible;
    public static bool Not(bool value) => !value;
    public static Visibility IfText(string? value) => string.IsNullOrEmpty(value) ? Visibility.Collapsed : Visibility.Visible;
    public static bool HasText(string? value) => !string.IsNullOrEmpty(value);
}
