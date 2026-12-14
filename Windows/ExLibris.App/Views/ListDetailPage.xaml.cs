using ExLibris.App.Services;
using ExLibris.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;

namespace ExLibris.App.Views;

/// <summary>A collection or a playlist: its books (or episodes) in order.</summary>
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
        Bindings.Update();
        _ = ViewModel.LoadAsync();
    }

    private void OnRefreshInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        ViewModel.LoadCommand.Execute(null);
    }

    // A long description shows four lines with More to open the rest.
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
