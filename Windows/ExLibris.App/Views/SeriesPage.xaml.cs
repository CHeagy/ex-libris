using ExLibris.App.Helpers;
using ExLibris.App.Services;
using ExLibris.App.ViewModels;
using ExLibris.Core.Api;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;

namespace ExLibris.App.Views;

/// <summary>Every series in the library, with the first few covers fanned out.</summary>
public sealed partial class SeriesPage : Page
{
    public SeriesListViewModel ViewModel { get; } = new();
    public AppState State => AppServices.State;

    public SeriesPage()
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
        if (ViewModel.Items.Count == 0 || ViewModel.IsLoading || State.SelectedLibrary is not { } library) return;
        ViewModel.Items.CollectionChanged -= OpenFirst;
        // The first series with more than one book shows the page best.
        DispatcherQueue.TryEnqueue(() =>
        {
            var series = ViewModel.Items.FirstOrDefault(s => s.Books.Count > 1) ?? ViewModel.Items[0];
            Navigation.OpenSeries(series.Id, library.Id, series.Name);
        });
    }

    private void OnSeriesClick(object sender, RoutedEventArgs e)
    {
        if (Clicked.Item<SeriesSummary>(sender) is { } series && State.SelectedLibrary is { } library)
            Navigation.OpenSeries(series.Id, library.Id, series.Name);
    }
}
