using ExLibris.App.Helpers;
using ExLibris.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace ExLibris.App.Views;

/// <summary>Everything downloaded to this PC.</summary>
public sealed partial class DownloadsPage : Page
{
    public DownloadsViewModel ViewModel { get; } = new();

    public DownloadsPage()
    {
        InitializeComponent();
        NavigationCacheMode = NavigationCacheMode.Required;
        Loaded += (_, _) => ViewModel.Attach();
        Unloaded += (_, _) => ViewModel.Detach();
    }

    private static DownloadRow? RowOf(object sender) => Clicked.Item<DownloadRow>(sender);

    private void OnOpen(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is { } row) DownloadsViewModel.Open(row);
    }

    private void OnPlay(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is { } row) _ = DownloadsViewModel.PlayAsync(row);
    }

    private void OnRetry(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is { } row) DownloadsViewModel.Retry(row);
    }

    private void OnRemove(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is { } row) _ = DownloadsViewModel.RemoveAsync(row);
    }

    private async void OnRemoveAll(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Remove all downloads?",
            Content = $"{ViewModel.Summary}. They can be downloaded again. Your listening progress stays.",
            PrimaryButtonText = "Remove All",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary) await ViewModel.RemoveAllAsync();
    }
}
