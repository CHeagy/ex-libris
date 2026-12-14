using ExLibris.App.Helpers;
using ExLibris.App.Services;
using ExLibris.App.ViewModels;
using ExLibris.Core.Api;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;

namespace ExLibris.App.Views;

/// <summary>Every author in the library, with their photo.</summary>
public sealed partial class AuthorsPage : Page
{
    public AuthorsListViewModel ViewModel { get; } = new();
    public AppState State => AppServices.State;

    public AuthorsPage()
    {
        InitializeComponent();
        // Kept while you open one of its entries, so Back returns to the same place.
        NavigationCacheMode = NavigationCacheMode.Required;
        Loaded += (_, _) => ViewModel.Attach();
        Unloaded += (_, _) => ViewModel.Detach();
        // --open-first opens the first entry once the list arrives (for checking a page by snapshot).
        if (Environment.GetCommandLineArgs().Contains("--open-first"))
            ViewModel.Items.CollectionChanged += OpenFirst;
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

    private void OpenFirst(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        if (ViewModel.Items.Count == 0 || ViewModel.IsLoading) return;
        ViewModel.Items.CollectionChanged -= OpenFirst;
        DispatcherQueue.TryEnqueue(() => Navigation.OpenAuthor(ViewModel.Items.OrderByDescending(a => a.NumBooks ?? 0).First().Id));
    }

    private void OnAuthorClick(object sender, RoutedEventArgs e)
    {
        if (Clicked.Item<AuthorSummary>(sender) is { } author) Navigation.OpenAuthor(author.Id);
    }
}
