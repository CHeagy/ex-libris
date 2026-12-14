using ExLibris.App.Helpers;
﻿using System.Runtime.InteropServices.WindowsRuntime;
using ExLibris.App.Services;
using ExLibris.App.ViewModels;
using ExLibris.Core.Api;
using ExLibris.Core.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;
using Windows.Storage.Streams;

namespace ExLibris.App.Views;

/// <summary>A book (or podcast) page. Like ItemDetailView.swift.</summary>
public sealed partial class ItemPage : Page
{
    public ItemViewModel ViewModel { get; private set; } = null!;
    private bool _expanded;

    public ItemPage()
    {
        InitializeComponent();
        Unloaded += (_, _) => ViewModel?.Detach();
        // The full-size cover starts fitted to the window.
        Zoom.SizeChanged += (_, e) =>
        {
            ZoomFrame.Width = ZoomImage.MaxWidth = e.NewSize.Width;
            ZoomFrame.Height = ZoomImage.MaxHeight = e.NewSize.Height;
        };
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is not LibraryItem item) return;
        ViewModel = new ItemViewModel(item);
        ViewModel.Attach();
        Bindings.Update();
        _ = ViewModel.LoadAsync();
        // --zoom-cover opens the cover full size (for checking by snapshot).
        if (Environment.GetCommandLineArgs().Contains("--zoom-cover")) OnCoverClick(this, new RoutedEventArgs());
        // --play presses Play once (for checking by snapshot; use with --mute --no-progress).
        if (!_autoPlayed && Environment.GetCommandLineArgs().Contains("--play"))
        {
            _autoPlayed = true;
            _ = ViewModel.PlayCommand.ExecuteAsync(null);
        }
        // --download presses Download once; --remove-download takes the download off this PC.
        if (!_autoDownloaded && Environment.GetCommandLineArgs().Contains("--download"))
        {
            _autoDownloaded = true;
            _ = ViewModel.DownloadCommand.ExecuteAsync(null);
        }
        if (!_autoDownloaded && Environment.GetCommandLineArgs().Contains("--remove-download"))
        {
            _autoDownloaded = true;
            _ = ViewModel.RemoveDownloadAsync();
        }
        // --read opens the reader once (use with --no-progress so trying it doesn't move your place).
        if (!_autoRead && Environment.GetCommandLineArgs().Contains("--read"))
        {
            _autoRead = true;
            DispatcherQueue.TryEnqueue(() => ViewModel.ReadCommand.Execute(null));
        }
    }

    private static bool _autoRead;

    private static bool _autoPlayed;
    private static bool _autoDownloaded;

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        ViewModel?.Detach();
    }

    private void OnRefreshInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        ViewModel.LoadCommand.Execute(null);
    }

    // ---- Links ----

    private void OnAuthorClick(object sender, RoutedEventArgs e)
    {
        if (Clicked.Item<AuthorRef>(sender) is { } author) Navigation.OpenAuthor(author.Id);
    }

    private void OnSeriesClick(object sender, RoutedEventArgs e)
    {
        if (Clicked.Item<SeriesRef>(sender) is not { } series) return;
        var libraryId = ViewModel.Item.LibraryId ?? AppServices.State.SelectedLibrary?.Id;
        if (libraryId is not null) Navigation.OpenSeries(series.Id, libraryId, series.Name);
    }

    // ---- Description: six lines, with More for the rest ----

    private void OnDescriptionSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!_expanded) MoreButton.Visibility = DescriptionText.IsTextTrimmed ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnMoreClick(object sender, RoutedEventArgs e)
    {
        _expanded = !_expanded;
        DescriptionText.MaxLines = _expanded ? 0 : 6;
        MoreButton.Content = _expanded ? "Less" : "More";
    }

    // ---- The cover, full size ----

    private async void OnCoverClick(object sender, RoutedEventArgs e)
    {
        var id = ViewModel.ItemId;
        // The saved cover straight away, then the original from the server.
        ZoomImage.Source = CoverLoader.Cached(id)?.Image;
        ZoomScroller.ChangeView(0, 0, 1, disableAnimation: true);
        Zoom.Visibility = Visibility.Visible;
        try
        {
            if (await AppServices.Api.CoverAsync(id, width: null) is not { } bytes || Zoom.Visibility != Visibility.Visible) return;
            var bitmap = new BitmapImage();
            using var stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(bytes.AsBuffer());
            stream.Seek(0);
            await bitmap.SetSourceAsync(stream);
            if (ViewModel.ItemId == id) ZoomImage.Source = bitmap;
        }
        catch (Exception ex)
        {
            Log.Error("Couldn't load the full-size cover", ex);
        }
    }

    private void CloseZoom() => Zoom.Visibility = Visibility.Collapsed;

    private void OnZoomClose(object sender, RoutedEventArgs e) => CloseZoom();

    private void OnZoomBackgroundTapped(object sender, TappedRoutedEventArgs e) => CloseZoom();

    /// <summary>A click on the picture itself doesn't close it.</summary>
    private void OnZoomImageTapped(object sender, TappedRoutedEventArgs e) => e.Handled = true;

    /// <summary>Double-click zooms in on that spot, or back out.</summary>
    private void OnZoomImageDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        e.Handled = true;
        if (ZoomScroller.ZoomFactor > 1.01f)
        {
            ZoomScroller.ChangeView(0, 0, 1);
            return;
        }
        var point = e.GetPosition(ZoomFrame);
        const float factor = 2.5f;
        ZoomScroller.ChangeView(point.X * factor - ZoomScroller.ViewportWidth / 2, point.Y * factor - ZoomScroller.ViewportHeight / 2, factor);
    }

    private void OnEscapeInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (Zoom.Visibility != Visibility.Visible) return;
        args.Handled = true;
        CloseZoom();
    }

    private void OnChapterClick(object sender, RoutedEventArgs e)
    {
        if (Clicked.Item<ChapterRow>(sender) is { } row) _ = ViewModel?.PlayFromAsync(row.Seconds);
    }

    private void OnBookmarkClick(object sender, RoutedEventArgs e)
    {
        if (Clicked.Item<BookmarkRow>(sender) is { } row) _ = ViewModel?.PlayFromAsync(row.Bookmark.Time);
    }

    /// <summary>Right-click, the Menu key or Shift+F10: Rename… and Delete.</summary>
    private void OnBookmarkContextRequested(UIElement sender, ContextRequestedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: BookmarkRow row } element) return;
        e.Handled = true;
        BookmarkActions.ShowMenu(row.Bookmark, element, e, () => XamlRoot);
    }

    private void OnEpisodeClick(object sender, RoutedEventArgs e)
    {
        if (Clicked.Item<EpisodeRow>(sender) is { } row) _ = ViewModel?.PlayEpisodeAsync(row.Id);
    }

    /// <summary>Download, Cancel or Retry; once downloaded, a menu to remove it.</summary>
    private void OnDownloadClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel is not { } vm) return;
        if (!vm.IsDownloaded)
        {
            _ = vm.DownloadCommand.ExecuteAsync(null);
            return;
        }
        var remove = new MenuFlyoutItem { Text = vm.RemoveLabel, Icon = new FontIcon { Glyph = "\uE74D" } };
        remove.Click += (_, _) => _ = vm.RemoveDownloadAsync();
        var menu = new MenuFlyout();
        menu.Items.Add(remove);
        menu.ShowAt(DownloadButton);
    }
}
