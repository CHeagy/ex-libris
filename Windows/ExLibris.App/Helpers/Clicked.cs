using Microsoft.UI.Xaml;

namespace ExLibris.App.Helpers;

public static class Clicked
{
    public static T? Item<T>(object? sender) where T : class =>
        sender is FrameworkElement element ? element.Tag as T ?? element.DataContext as T : null;
}
