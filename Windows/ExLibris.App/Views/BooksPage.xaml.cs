using ExLibris.App.Services;
using ExLibris.App.ViewModels;
using ExLibris.Core.Browse;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;

namespace ExLibris.App.Views;

public sealed partial class BooksPage : Page
{
    public BooksViewModel ViewModel { get; } = new();
    public AppState State => AppServices.State;

    public BooksPage()
    {
        InitializeComponent();
        NavigationCacheMode = NavigationCacheMode.Required;
        Loaded += (_, _) =>
        {
            ViewModel.Attach();
            if (Environment.GetCommandLineArgs().FirstOrDefault(a => a.StartsWith("--search=", StringComparison.Ordinal)) is { } arg
                && ViewModel.Query.Length == 0)
                ViewModel.Query = arg[9..];
        };
        Unloaded += (_, _) => ViewModel.Detach();
        ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(BooksViewModel.Filter)) UpdateChips();
            if (e.PropertyName is nameof(BooksViewModel.IsLoading) && !ViewModel.IsLoading) LoadMoreIfNearEnd();
        };
    }

    private void OnViewChanged(object? sender, ScrollViewerViewChangedEventArgs e) => LoadMoreIfNearEnd();
    private void OnGridSizeChanged(object sender, SizeChangedEventArgs e) => LoadMoreIfNearEnd();

    private void LoadMoreIfNearEnd()
    {
        if (ViewModel.IsSearching || ViewModel.IsFiltering || ViewModel.Items.Count == 0) return;
        if (Scroller.VerticalOffset >= Scroller.ScrollableHeight - Math.Max(600, Scroller.ViewportHeight))
            _ = ViewModel.LoadMoreAsync();
    }

    private void OnFindInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        SearchBox.Focus(FocusState.Keyboard);
    }

    private void OnRefreshInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        ViewModel.ReloadCommand.Execute(null);
    }

    private void OnSortMenuOpening(object sender, object e)
    {
        SortMenu.Items.Clear();
        foreach (var sort in BookSorts.All)
        {
            var item = new RadioMenuFlyoutItem { Text = sort.Label(), GroupName = "sort", IsChecked = sort == ViewModel.Sort };
            item.Click += (_, _) => ViewModel.Sort = sort;
            SortMenu.Items.Add(item);
        }
    }

    private void OnFilterMenuOpening(object sender, object e)
    {
        var filter = ViewModel.Filter;
        FilterMenu.Items.Clear();
        foreach (var progress in Enum.GetValues<ProgressFilter>())
        {
            var item = new RadioMenuFlyoutItem
            {
                Text = BookFilter.Label(progress), GroupName = "progress", IsChecked = filter.Progress == progress,
            };
            item.Click += (_, _) => ViewModel.Filter = ViewModel.Filter with { Progress = progress };
            FilterMenu.Items.Add(item);
        }

        AddChoices(filter.Genre is null ? "Genre" : $"Genre: {filter.Genre}", "Any Genre", ViewModel.Genres, filter.Genre,
                   value => ViewModel.Filter = ViewModel.Filter with { Genre = value });
        AddChoices(filter.Narrator is null ? "Narrator" : $"Narrator: {filter.Narrator}", "Any Narrator", ViewModel.Narrators,
                   filter.Narrator, value => ViewModel.Filter = ViewModel.Filter with { Narrator = value });

        if (ViewModel.Genres.Count == 0 && ViewModel.Narrators.Count == 0)
        {
            FilterMenu.Items.Add(new MenuFlyoutSeparator());
            FilterMenu.Items.Add(new MenuFlyoutItem { Text = "Genres and narrators are still loading…", IsEnabled = false });
        }

        if (filter.IsActive)
        {
            FilterMenu.Items.Add(new MenuFlyoutSeparator());
            var clear = new MenuFlyoutItem { Text = "Clear Filters", Icon = new FontIcon { Glyph = "\uE894" } };
            clear.Click += OnClearFilters;
            FilterMenu.Items.Add(clear);
        }
    }

    private void AddChoices(string title, string anyLabel, IReadOnlyList<string> options, string? current, Action<string?> choose)
    {
        if (options.Count == 0) return;
        var sub = new MenuFlyoutSubItem { Text = title };
        var any = new RadioMenuFlyoutItem { Text = anyLabel, GroupName = title, IsChecked = current is null };
        any.Click += (_, _) => choose(null);
        sub.Items.Add(any);
        foreach (var option in options)
        {
            var item = new RadioMenuFlyoutItem { Text = option, GroupName = title, IsChecked = option == current };
            item.Click += (_, _) => choose(option);
            sub.Items.Add(item);
        }
        if (FilterMenu.Items.Count > 0 && FilterMenu.Items[^1] is not MenuFlyoutSubItem) FilterMenu.Items.Add(new MenuFlyoutSeparator());
        FilterMenu.Items.Add(sub);
    }

    private void OnClearFilters(object sender, RoutedEventArgs e) => ViewModel.Filter = new BookFilter();

    private void UpdateChips()
    {
        var filter = ViewModel.Filter;
        if (filter.IsActive)
            FilterIcon.Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AccentTextFillColorPrimaryBrush"];
        else
            FilterIcon.ClearValue(IconElement.ForegroundProperty);
        Chips.Children.Clear();
        if (filter.Progress != ProgressFilter.Any)
            Chips.Children.Add(Chip(BookFilter.Label(filter.Progress), () => ViewModel.Filter = ViewModel.Filter with { Progress = ProgressFilter.Any }));
        if (filter.Genre is { } genre)
            Chips.Children.Add(Chip(genre, () => ViewModel.Filter = ViewModel.Filter with { Genre = null }));
        if (filter.Narrator is { } narrator)
            Chips.Children.Add(Chip(narrator, () => ViewModel.Filter = ViewModel.Filter with { Narrator = null }));
    }

    private static Button Chip(string text, Action remove)
    {
        var button = new Button
        {
            Padding = new Thickness(10, 3, 8, 4),
            CornerRadius = new CornerRadius(12),
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 6,
                Children =
                {
                    new TextBlock { Text = text },
                    new FontIcon { Glyph = "\uE711", FontSize = 10 },
                },
            },
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, $"Remove filter {text}");
        button.Click += (_, _) => remove();
        return button;
    }
}
