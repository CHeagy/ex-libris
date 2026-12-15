using System.ComponentModel;
using ExLibris.App.Services;
using ExLibris.App.ViewModels;
using ExLibris.Core.Api;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;

namespace ExLibris.App.Views;

public sealed partial class EditItemPage : Page
{
    public EditItemViewModel ViewModel { get; private set; } = null!;

    public EditItemPage()
    {
        InitializeComponent();
        Unloaded += (_, _) => { if (ViewModel is not null) ViewModel.PropertyChanged -= OnViewModelChanged; };
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is not LibraryItem item) return;
        ViewModel = new EditItemViewModel(item);
        ViewModel.PropertyChanged += OnViewModelChanged;
        Bindings.Update();
        await ViewModel.LoadAsync();
        if (ViewModel.LoadError is not null) return;
        Form.Visibility = Visibility.Visible;
        TitleBox.Focus(FocusState.Programmatic);
        TitleBox.Select(TitleBox.Text.Length, 0);
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(EditItemViewModel.NewCoverUrl)) return;
        var url = ViewModel.NewCoverUrl;
        var hasNew = url is not null && Uri.TryCreate(url, UriKind.Absolute, out _);
        NewCover.Source = hasNew ? new BitmapImage(new Uri(url!)) : null;
        NewCover.Visibility = NewBadge.Visibility = KeepCoverButton.Visibility = hasNew ? Visibility.Visible : Visibility.Collapsed;
        CurrentCover.Visibility = hasNew ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Leave()
    {
        if (Frame.CanGoBack) Frame.GoBack();
        else Navigation.ShowSection("books");
    }

    private async void OnSaveClick(object sender, RoutedEventArgs e)
    {
        if (await ViewModel.SaveAsync()) Leave();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e) => Leave();

    private async void OnMatchClick(object sender, RoutedEventArgs e)
    {
        if (await EditDialogs.MatchAsync(XamlRoot, ViewModel.ItemId, ViewModel.Title.Trim(), ViewModel.FirstAuthor) is { } chosen)
            ViewModel.Apply(chosen.Match, chosen.Provider);
    }

    private async void OnCoverClick(object sender, RoutedEventArgs e)
    {
        if (await EditDialogs.CoverAsync(XamlRoot, ViewModel.Title.Trim(), ViewModel.FirstAuthor) is { } url)
            ViewModel.NewCoverUrl = url;
    }

    private void OnKeepCoverClick(object sender, RoutedEventArgs e) => ViewModel.NewCoverUrl = null;

    private void OnRemoveSeriesClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: SeriesRow row }) ViewModel.RemoveSeries(row);
    }

    private void OnAddSeriesClick(object sender, RoutedEventArgs e)
    {
        var row = ViewModel.AddSeries();
        SeriesList.UpdateLayout();
        if (SeriesList.ContainerFromItem(row) is DependencyObject container && FirstTextBox(container) is { } box)
            box.Focus(FocusState.Keyboard);
    }

    private static TextBox? FirstTextBox(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is TextBox box) return box;
            if (FirstTextBox(child) is { } found) return found;
        }
        return null;
    }
}
