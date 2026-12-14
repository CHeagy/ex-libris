using Microsoft.UI.Xaml;

namespace ExLibris.App.Helpers;

/// <summary>
/// The item a button in a list stands for. Each such button carries its item in Tag
/// (Tag="{x:Bind}"): ItemsRepeater doesn't always give its elements a DataContext, so a click
/// that went by DataContext alone could find nothing and quietly do nothing.
/// </summary>
public static class Clicked
{
    public static T? Item<T>(object? sender) where T : class =>
        sender is FrameworkElement element ? element.Tag as T ?? element.DataContext as T : null;
}
