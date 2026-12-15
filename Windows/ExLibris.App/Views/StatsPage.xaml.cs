using ExLibris.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace ExLibris.App.Views;

public sealed partial class StatsPage : Page
{
    public StatsViewModel ViewModel { get; } = new();

    public StatsPage()
    {
        InitializeComponent();
        Loaded += (_, _) => ViewModel.Attach();
        Unloaded += (_, _) => ViewModel.Detach();
    }

    private void OnRefreshInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        ViewModel.LoadCommand.Execute(null);
    }

    private void OnBookClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is StatsBookRow row) _ = ViewModel.OpenAsync(row);
    }
}
