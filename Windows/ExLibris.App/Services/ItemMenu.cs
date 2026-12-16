using ExLibris.Core.Api;
using ExLibris.Core.Diagnostics;
using ExLibris.Core.Downloads;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;

namespace ExLibris.App.Services;

public sealed record MenuTarget(LibraryItem Item, string? EpisodeId = null, ListRowActions? Row = null);

public static class ItemMenu
{
    private static AppState State => AppServices.State;
    private static Player Player => AppServices.Player;

    public static void Attach(FrameworkElement element, Func<MenuTarget?> target)
    {
        var flyout = new MenuFlyout();
        flyout.Opening += (_, _) =>
        {
            flyout.Items.Clear();
            if (target() is { } t) Fill(flyout.Items, t, element);
        };
        element.ContextFlyout = flyout;
        if (OpenFirstForTesting)
        {
            element.Loaded += (_, _) => Shown.Add((element, flyout));
            if (!_testTimerStarted)
            {
                _testTimerStarted = true;
                _ = OpenFirstAsync();
            }
        }
    }

    private static readonly bool OpenFirstForTesting = Helpers.TestHooks.Has("--menu-first");
    private static readonly List<(FrameworkElement Element, MenuFlyout Flyout)> Shown = [];
    private static bool _testTimerStarted;

    private static async Task OpenFirstAsync()
    {
        await Task.Delay(TimeSpan.FromSeconds(8));
        var first = Shown.FirstOrDefault(s => s.Element.XamlRoot is not null && s.Element.ActualWidth > 0);
        Log.Info($"Opening a menu for testing ({Shown.Count} books seen)");
        first.Flyout?.ShowAt(first.Element);
    }

    private static void Fill(IList<MenuFlyoutItemBase> items, MenuTarget target, FrameworkElement anchor)
    {
        var item = target.Item;
        var episodeId = target.EpisodeId;
        var id = item.Id;
        var isPodcast = item.IsPodcast;
        var wholePodcast = isPodcast && episodeId is null;
        var isCurrent = Player.IsCurrent(id, episodeId);
        var progress = State.Progress(id, episodeId);
        var downloads = AppServices.Downloads;
        var ebooks = AppServices.Ebooks;
        var readable = !isPodcast && EbookFiles.CanRead(item);
        var hasAudio = !wholePodcast && (isPodcast || item.Media.HasAudio || downloads.IsDownloaded(id));

        if (readable)
            items.Add(Item($"Read {item.Media.EbookKind?.ToUpperInvariant()}", "", () => Navigation.OpenReader(item)));
        if (hasAudio)
        {
            var label = isCurrent && Player.IsPlaying ? "Pause" : isCurrent || progress is { CurrentTime: > 0, IsFinished: false } ? "Resume" : "Play";
            items.Add(Item(label, isCurrent && Player.IsPlaying ? "" : "", () =>
            {
                if (isCurrent) Player.TogglePlayPause();
                else _ = Player.PlayAsync(id, episodeId);
            }));
        }
        Separate(items);

        items.Add(Item(isPodcast ? "View Podcast" : "View Book", isPodcast ? "" : "", () => Navigation.OpenItem(item)));
        if (!isPodcast)
        {
            items.Add(Item("View Author", "", () => _ = ViewAuthorAsync(item, anchor)));
            if (item.Media.Metadata.Series.Count > 0 || !string.IsNullOrEmpty(item.Media.Metadata.SeriesName))
                items.Add(Item("View Series", "", () => _ = ViewSeriesAsync(item, anchor)));
        }
        if (AppServices.Lists.PlaylistRef(item, episodeId) is { } playlistItem)
            items.Add(PlaylistMenu(playlistItem, anchor));
        if (AppServices.Lists.CanAddToCollection(item))
            items.Add(CollectionMenu(id, anchor));
        if (!isPodcast && State.MayUpdate)
            items.Add(Item("Edit Details…", "\uE70F", () => Navigation.EditItem(item)));
        if (hasAudio)
            items.Add(Item("Copy Shortcut Link", "\uE71B", () => CopyLink(Core.Storage.LaunchAction.PlayLink(id, episodeId), anchor)));
        Separate(items);

        if (hasAudio && State.MayDownload && (item.Media.HasAudio || isPodcast || downloads.Record(id, episodeId) is not null))
        {
            var record = downloads.Record(id, episodeId);
            if (record?.IsComplete == true)
                items.Add(Item("Remove Download", "", () => Run("remove the download", () => DownloadActions.RemoveAsync(id, episodeId))));
            else if (record is not null && record.State != DownloadState.Failed)
                items.Add(Item("Cancel Download", "", () => Run("cancel the download", () => downloads.CancelOrRemoveAsync(id, episodeId))));
            else if (record is not null)
                items.Add(Item("Retry Download", "", () => downloads.Retry(id, episodeId)));
            else
                items.Add(Item("Download", "", () => Run("start the download", () => DownloadActions.StartAsync(id, episodeId))));
        }
        if (readable && State.MayDownload)
        {
            var onlyEbook = !item.Media.HasAudio;
            if (ebooks.IsSaved(id))
                items.Add(Item(onlyEbook ? "Remove Download" : "Remove E-book Download", "",
                    () => Run("remove the e-book", () => DownloadActions.RemoveAsync(id))));
            else if (!ebooks.IsSaving(id))
                items.Add(Item(onlyEbook ? "Download" : "Download E-book", "",
                    () => Run("download the e-book", async () => await ebooks.FileAsync(await AppServices.Api.ItemAsync(id)))));
        }

        if (!wholePodcast)
        {
            var finished = progress?.IsFinished == true;
            items.Add(Item(finished ? "Mark as Not Finished" : "Mark as Finished", finished ? "" : "",
                () => Run(finished ? "mark it as not finished" : "mark it as finished", () => State.SetFinishedAsync(id, episodeId, !finished))));
            if (progress is { IsFinished: false, CurrentTime: > 0 } && !State.IsHiddenFromContinueListening(id, episodeId))
                items.Add(Item("Hide from Continue Listening", "",
                    () => Run("hide it from Continue Listening", () => State.HideFromContinueListeningAsync(id, episodeId))));
            if (progress is not null && !isCurrent)
                items.Add(Item("Reset Progress…", "", () => _ = ConfirmResetAsync(item, episodeId, anchor)));
        }

        if (target.Row is { } row)
        {
            Separate(items);
            if (row.MoveUp is { } up) items.Add(Item("Move Up", "\uE74A", up, "Alt+Up"));
            if (row.MoveDown is { } down) items.Add(Item("Move Down", "\uE74B", down, "Alt+Down"));
            items.Add(Item(row.RemoveLabel, "\uE738", row.Remove, "Delete"));
        }

        while (items.Count > 0 && items[^1] is MenuFlyoutSeparator) items.RemoveAt(items.Count - 1);
    }

    private static MenuFlyoutSubItem PlaylistMenu(PlaylistItemRef target, FrameworkElement anchor)
    {
        var lists = AppServices.Lists;
        var menu = new MenuFlyoutSubItem { Text = "Add to Playlist", Icon = new FontIcon { Glyph = "\uE90B" } };
        void Fill()
        {
            menu.Items.Clear();
            if (!lists.IsReady) menu.Items.Add(new MenuFlyoutItem { Text = "Loading…", IsEnabled = false });
            else
                foreach (var playlist in lists.Playlists)
                    menu.Items.Add(Toggle(playlist.Name, playlist.Contains(target), () => _ = lists.TogglePlaylistAsync(playlist, target)));
            Separate(menu.Items);
            menu.Items.Add(Item("New Playlist…", "\uE710", () => _ = ListDialogs.NewPlaylistAsync(anchor.XamlRoot, target)));
        }
        Fill();
        if (!lists.IsReady) _ = RefillAsync(Fill);
        return menu;
    }

    private static MenuFlyoutSubItem CollectionMenu(string bookId, FrameworkElement anchor)
    {
        var lists = AppServices.Lists;
        var menu = new MenuFlyoutSubItem { Text = "Add to Collection", Icon = new FontIcon { Glyph = "\uE8F1" } };
        void Fill()
        {
            menu.Items.Clear();
            if (!lists.IsReady) menu.Items.Add(new MenuFlyoutItem { Text = "Loading…", IsEnabled = false });
            else
                foreach (var collection in lists.Collections)
                    menu.Items.Add(Toggle(collection.Name, collection.Contains(bookId), () => _ = lists.ToggleCollectionAsync(collection, bookId)));
            Separate(menu.Items);
            menu.Items.Add(Item("New Collection…", "\uE710", () => _ = ListDialogs.NewCollectionAsync(anchor.XamlRoot, bookId)));
        }
        Fill();
        if (!lists.IsReady) _ = RefillAsync(Fill);
        return menu;
    }

    private static async Task RefillAsync(Action fill)
    {
        await AppServices.Lists.EnsureLoadedAsync();
        fill();
    }

    private static ToggleMenuFlyoutItem Toggle(string text, bool on, Action action)
    {
        var item = new ToggleMenuFlyoutItem { Text = text, IsChecked = on };
        item.Click += (_, _) => action();
        return item;
    }

    public static void Show(FrameworkElement anchor, MenuTarget target, ContextRequestedEventArgs e)
    {
        var menu = new MenuFlyout();
        Fill(menu.Items, target, anchor);
        if (menu.Items.Count == 0) return;
        e.Handled = true;
        if (e.TryGetPosition(anchor, out var point)) menu.ShowAt(anchor, new FlyoutShowOptions { Position = point });
        else menu.ShowAt(anchor);
    }

    /// <summary>Copies a link that plays this book, for a desktop shortcut or another app.</summary>
    private static void CopyLink(string link, FrameworkElement anchor)
    {
        var package = new Windows.ApplicationModel.DataTransfer.DataPackage();
        package.SetText(link);
        Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(package);
        Log.Info("Copied a shortcut link");
        Helpers.Accessible.Announce(anchor, "Shortcut link copied", "ShortcutLinkCopied");
    }

    private static MenuFlyoutItem Item(string text, string glyph, Action action, string? keys = null)
    {
        var item = new MenuFlyoutItem { Text = text, Icon = new FontIcon { Glyph = glyph } };
        if (keys is not null) item.KeyboardAcceleratorTextOverride = keys;
        item.Click += (_, _) => action();
        return item;
    }

    private static void Separate(IList<MenuFlyoutItemBase> items)
    {
        if (items.Count > 0 && items[^1] is not MenuFlyoutSeparator) items.Add(new MenuFlyoutSeparator());
    }

    private static async void Run(string what, Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception e)
        {
            Log.Error($"Couldn't {what}", e);
            Player.ErrorMessage = $"Couldn't {what}: {ApiException.Describe(e)}";
        }
    }

    private static async Task ViewAuthorAsync(LibraryItem item, FrameworkElement anchor)
    {
        try
        {
            var authors = item.Media.Metadata.Authors.Count > 0 ? item.Media.Metadata.Authors
                : (await AppServices.Api.ItemAsync(item.Id)).Media.Metadata.Authors;
            if (authors.Count == 0) Player.ErrorMessage = "No author is listed for this book.";
            else if (authors.Count == 1) Navigation.OpenAuthor(authors[0].Id);
            else Choose(anchor, authors.Select(a => (a.Name, (Action)(() => Navigation.OpenAuthor(a.Id)))));
        }
        catch (Exception e)
        {
            Log.Error("Couldn't find the author", e);
            Player.ErrorMessage = $"Couldn't find the author: {ApiException.Describe(e)}";
        }
    }

    private static async Task ViewSeriesAsync(LibraryItem item, FrameworkElement anchor)
    {
        try
        {
            var full = item.Media.Metadata.Series.Count > 0 && item.LibraryId is not null ? item : await AppServices.Api.ItemAsync(item.Id);
            var series = full.Media.Metadata.Series;
            var libraryId = full.LibraryId ?? State.SelectedLibrary?.Id;
            if (libraryId is null || series.Count == 0)
                Player.ErrorMessage = "This book isn't part of a series.";
            else if (series.Count == 1) Navigation.OpenSeries(series[0].Id, libraryId, series[0].Name);
            else Choose(anchor, series.Select(s => (s.Name, (Action)(() => Navigation.OpenSeries(s.Id, libraryId, s.Name)))));
        }
        catch (Exception e)
        {
            Log.Error("Couldn't find the series", e);
            Player.ErrorMessage = $"Couldn't find the series: {ApiException.Describe(e)}";
        }
    }

    private static void Choose(FrameworkElement anchor, IEnumerable<(string Name, Action Open)> choices)
    {
        var menu = new MenuFlyout();
        foreach (var (name, open) in choices) menu.Items.Add(Item(name, "", open));
        menu.ShowAt(anchor, new FlyoutShowOptions { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft });
    }

    private static async Task ConfirmResetAsync(LibraryItem item, string? episodeId, FrameworkElement anchor)
    {
        if (anchor.XamlRoot is null) return;
        var title = episodeId is null ? item.Title : item.RecentEpisode?.DisplayTitle ?? item.Title;
        var dialog = new ContentDialog
        {
            XamlRoot = anchor.XamlRoot,
            Title = $"Reset your progress in “{title}”?",
            Content = "This can't be undone.",
            PrimaryButtonText = "Reset Progress",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        Run("reset the progress", () => State.ResetProgressAsync(item.Id, episodeId));
    }
}
