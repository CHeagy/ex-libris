using ExLibris.App.Services;
using ExLibris.Core.Diagnostics;
using ExLibris.Core.Downloads;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Windows.System;

namespace ExLibris.App.Views;

/// <summary>The signed-in window: sidebar on the left, pages on the right, with Back for pages opened from them.</summary>
public sealed partial class ShellPage : Page
{
    public AppState State => AppServices.State;

    /// <summary>The sidebar's pages.</summary>
    private static readonly Dictionary<string, Type> Sections = new()
    {
        ["home"] = typeof(HomePage),
        ["books"] = typeof(BooksPage),
        ["series"] = typeof(SeriesPage),
        ["authors"] = typeof(AuthorsPage),
        ["lists"] = typeof(ListsPage),
        ["downloads"] = typeof(DownloadsPage),
    };

    public ShellPage()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            // --page=books opens on that page (for checking a page by snapshot).
            var start = Environment.GetCommandLineArgs().FirstOrDefault(a => a.StartsWith("--page=", StringComparison.Ordinal))?[7..];
            UpdateLibraryLabels();
            Go(start is not null && ItemFor(start) is { Visibility: Visibility.Visible } ? start : "home");
            UpdateAccountInfo();
            State.PropertyChanged += OnStateChanged;
            Navigation.PageRequested += OnPageRequested;
            // --open-item=ID opens that book's page (for checking by snapshot).
            if (Environment.GetCommandLineArgs().FirstOrDefault(a => a.StartsWith("--open-item=", StringComparison.Ordinal))?[12..] is { } itemId)
                _ = OpenItemForTestingAsync(itemId);
            // --reader-file=PATH opens an EPUB or PDF on this PC in the reader (for checking the reader).
            if (ReaderPage.TestFile is { } file) _ = OpenReaderForTestingAsync(file);
        };
        Unloaded += (_, _) =>
        {
            State.PropertyChanged -= OnStateChanged;
            Navigation.PageRequested -= OnPageRequested;
        };

        // Back: Alt+Left, and the mouse's back button.
        var altLeft = new KeyboardAccelerator { Key = VirtualKey.Left, Modifiers = VirtualKeyModifiers.Menu };
        altLeft.Invoked += (_, e) => e.Handled = GoBack();
        KeyboardAccelerators.Add(altLeft);
        PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(this).Properties.PointerUpdateKind == PointerUpdateKind.XButton1Pressed) e.Handled = GoBack();
        };
    }

    private void OnStateChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppState.AccountType) or nameof(AppState.ServerDisplay)) UpdateAccountInfo();
        if (e.PropertyName is nameof(AppState.SelectedLibrary))
        {
            UpdateLibraryLabels();
            // Pages opened from the old library don't belong to the new one: go back to the section,
            // or Home if the section isn't there any more (no Series in a podcast library).
            if (!Sections.ContainsValue(ContentFrame.CurrentSourcePageType) || Nav.SelectedItem is NavigationViewItem { Visibility: Visibility.Collapsed })
            {
                var tag = Nav.SelectedItem is NavigationViewItem { Visibility: Visibility.Visible, Tag: string t } ? t : "home";
                Go(tag, force: true);
                ContentFrame.BackStack.Clear();
                Nav.IsBackEnabled = false;
            }
        }
    }

    private NavigationViewItem? ItemFor(string tag) =>
        Nav.MenuItems.OfType<NavigationViewItem>().FirstOrDefault(i => (string)i.Tag == tag);

    /// <summary>A podcast library lists podcasts, not books, and has no series or authors.</summary>
    private void UpdateLibraryLabels()
    {
        var podcasts = State.SelectedLibrary?.IsPodcastLibrary == true;
        BooksItem.Content = podcasts ? "Podcasts" : "Books";
        SeriesItem.Visibility = AuthorsItem.Visibility = podcasts ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UpdateAccountInfo()
    {
        AccountInfoItem.Text = string.Join(" Â· ", new[] { State.AccountTypeLabel, State.ServerDisplay }
            .Where(s => !string.IsNullOrEmpty(s)));
    }

    // ---- Moving between pages ----

    private void OnSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if ((args.SelectedItem as NavigationViewItem)?.Tag is string tag) Go(tag);
    }

    /// <summary>Clicking the section you're already in (from one of its pages) takes you back to it.</summary>
    private void OnItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (args.InvokedItemContainer?.Tag is string tag) Go(tag);
    }

    private void Go(string tag, bool force = false)
    {
        if (!Sections.TryGetValue(tag, out var page)) return;
        if (ItemFor(tag) is { } item && !ReferenceEquals(Nav.SelectedItem, item)) Nav.SelectedItem = item;
        if (force || ContentFrame.CurrentSourcePageType != page) ContentFrame.Navigate(page);
    }

    private void OnPageRequested(Type page, object? parameter) => ContentFrame.Navigate(page, parameter);

    private void OnBackRequested(NavigationView sender, NavigationViewBackRequestedEventArgs args) => GoBack();

    private bool GoBack()
    {
        if (!ContentFrame.CanGoBack) return false;
        ContentFrame.GoBack();
        return true;
    }

    private void OnNavigated(object sender, NavigationEventArgs e)
    {
        Nav.IsBackEnabled = ContentFrame.CanGoBack;
        // Keep the sidebar showing which section you're in.
        var tag = Sections.FirstOrDefault(s => s.Value == e.SourcePageType).Key;
        if (tag is not null && ItemFor(tag) is { } item && !ReferenceEquals(Nav.SelectedItem, item)) Nav.SelectedItem = item;
    }

    private async void OnSignOut(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = $"Sign out of {State.ServerDisplay}?",
            Content = "Downloaded titles stay on this PC.",
            PrimaryButtonText = "Sign Out",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        try
        {
            // Save your place before the sign-in goes.
            await AppServices.Player.StopAsync(wait: true);
            await State.FlushEbookPlacesAsync();
            await State.SignOutAsync();
        }
        catch (Exception ex)
        {
            Log.Error("Sign-out failed", ex);
        }
    }

    /// <summary>Waits for the library to load (which goes back to Home) before opening the reader.</summary>
    private static async Task OpenReaderForTestingAsync(string file)
    {
        await Task.Delay(TimeSpan.FromSeconds(3));
        Navigation.OpenReader(DownloadActions.ToItem(new SavedEbook
        {
            ItemId = "reader-test", Title = Path.GetFileNameWithoutExtension(file), Format = Path.GetExtension(file).TrimStart('.'),
        }));
    }

    private static async Task OpenItemForTestingAsync(string itemId)
    {
        try
        {
            Navigation.OpenItem(await AppServices.Api.ItemAsync(itemId));
        }
        catch (Exception e)
        {
            Log.Error($"Couldn't open {itemId}", e);
            if (AppServices.Downloads.Record(itemId) is { } record) Navigation.OpenItem(DownloadActions.ToItem(record));
        }
    }
}
