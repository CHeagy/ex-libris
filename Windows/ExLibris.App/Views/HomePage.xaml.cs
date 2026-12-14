using ExLibris.App.Services;
using ExLibris.App.ViewModels;
using Microsoft.UI.Xaml.Controls;

namespace ExLibris.App.Views;

public sealed partial class HomePage : Page
{
    public HomeViewModel ViewModel { get; } = new();
    public AppState State => AppServices.State;

    public HomePage()
    {
        InitializeComponent();
        NavigationCacheMode = Microsoft.UI.Xaml.Navigation.NavigationCacheMode.Required;
        Loaded += (_, _) => ViewModel.Attach();
        Unloaded += (_, _) => ViewModel.Detach();
        if (Environment.GetCommandLineArgs().Contains("--open-first"))
            ViewModel.Shelves.CollectionChanged += OpenFirst;
    }

    private void OpenFirst(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        if (ViewModel.Shelves.Count == 0) return;
        ViewModel.Shelves.CollectionChanged -= OpenFirst;
        DispatcherQueue.TryEnqueue(() => Navigation.OpenItem(ViewModel.Shelves[0].Items[0]));
    }
}
