using ExLibris.App.Helpers;
using ExLibris.App.Services;
using ExLibris.App.ViewModels;
using ExLibris.Core.Api;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;

namespace ExLibris.App.Views;

/// <summary>Collections (shared) and your own playlists.</summary>
public sealed partial class ListsPage : Page
{
    public ListsViewModel ViewModel { get; } = new();
    public AppState State => AppServices.State;

    public ListsPage()
    {
        InitializeComponent();
        // Kept while you open one of its entries, so Back returns to the same place.
        NavigationCacheMode = NavigationCacheMode.Required;
        Loaded += (_, _) => ViewModel.Attach();
        Unloaded += (_, _) => ViewModel.Detach();
    }

    private void OnFindInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        SearchBox.Focus(FocusState.Keyboard);
    }

    private void OnRefreshInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        ViewModel.LoadCommand.Execute(null);
    }

    private void OnListClick(object sender, RoutedEventArgs e) =>
        Clicked.Item<ListCard>(sender)?.Open();
}
