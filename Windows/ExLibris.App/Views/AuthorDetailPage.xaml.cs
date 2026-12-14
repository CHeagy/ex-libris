using ExLibris.App.Services;
using ExLibris.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;

namespace ExLibris.App.Views;

/// <summary>An author: photo, bio and their books in this library.</summary>
public sealed partial class AuthorDetailPage : Page
{
    public AuthorDetailViewModel ViewModel { get; private set; } = null!;
    private bool _expanded;

    public AuthorDetailPage()
    {
        InitializeComponent();
        Loaded += (_, _) => ViewModel?.Attach();
        Unloaded += (_, _) => ViewModel?.Detach();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is not string target) return;
        ViewModel = new AuthorDetailViewModel(target);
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
