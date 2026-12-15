using ExLibris.App.Services;
using ExLibris.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;

namespace ExLibris.App.Views;

public sealed partial class ListDetailPage : Page
{
    public ListDetailViewModel ViewModel { get; private set; } = null!;
    private bool _expanded;

    public ListDetailPage()
    {
        InitializeComponent();
        Loaded += (_, _) => ViewModel?.Attach();
        Unloaded += (_, _) => ViewModel?.Detach();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is not ListTarget target) return;
        ViewModel = new ListDetailViewModel(target);
        ViewModel.Moved += FocusRowSoon;
        ViewModel.Gone += GoBack;
        Bindings.Update();
        _ = ViewModel.LoadAsync();
    }

    private void OnRefreshInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        ViewModel.LoadCommand.Execute(null);
    }

    private void OnDragItemsCompleted(ListViewBase sender, DragItemsCompletedEventArgs args)
    {
        if (args.DropResult == Windows.ApplicationModel.DataTransfer.DataPackageOperation.Move) _ = ViewModel.OrderChangedAsync();
    }

    private void FocusRowSoon(int index) => DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
    {
        RowList.UpdateLayout();
        if (RowList.ContainerFromIndex(index) is ListViewItem { ContentTemplateRoot: Grid grid }
            && grid.Children.OfType<Controls.EntryRow>().FirstOrDefault() is { } row) row.FocusRow();
    });

    private void GoBack()
    {
        if (Frame.CanGoBack) Frame.GoBack();
        else Navigation.ShowSection("lists");
    }

    private async void OnEditClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.IsPlaylist)
        {
            if (await ListDialogs.AskNameAsync(XamlRoot, "Rename Playlist", null, ViewModel.Name, "Rename") is { } name)
                await ViewModel.RenameAsync(name);
        }
        else if (await ListDialogs.EditCollectionAsync(XamlRoot, ViewModel.Name, ViewModel.RawDescription) is { } details)
            await ViewModel.UpdateDetailsAsync(details.Name, details.Description);
    }

    private async void OnDeleteClick(object sender, RoutedEventArgs e)
    {
        var (title, message, action) = ViewModel.IsPlaylist
            ? ($"Delete “{ViewModel.Name}”?", "The items stay in your library.", "Delete Playlist")
            : ($"Delete “{ViewModel.Name}”?", "This deletes the collection for everyone. The books stay in your library.", "Delete Collection");
        if (!await ListDialogs.ConfirmAsync(XamlRoot, title, message, action)) return;
        if (await ViewModel.DeleteAsync()) GoBack();
    }

    private void OnDescriptionSizeChanged(object sender, SizeChangedEventArgs e) => UpdateMore();

    private void OnMoreClick(object sender, RoutedEventArgs e)
    {
        _expanded = !_expanded;
        DescriptionText.MaxLines = _expanded ? 0 : 4;
        MoreButton.Content = _expanded ? "Less" : "More";
    }

    private void UpdateMore()
    {
        if (_expanded) return;
        MoreButton.Visibility = DescriptionText.IsTextTrimmed ? Visibility.Visible : Visibility.Collapsed;
    }
}
