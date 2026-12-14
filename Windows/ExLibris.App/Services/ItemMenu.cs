using ExLibris.Core.Api;
using ExLibris.Core.Diagnostics;
using ExLibris.Core.Downloads;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace ExLibris.App.Services;

/// <summary>A book (or podcast episode) a right-click menu is for.</summary>
public sealed record MenuTarget(LibraryItem Item, string? EpisodeId = null);

/// <summary>
/// The right-click menu on a book, wherever it shows: Read, Play, View Book, Author and Series,
/// Download or Remove, Mark as Finished, Hide from Continue Listening and Reset Progress. Built
/// afresh each time it opens, so it always matches the book's state. Like ItemMenuItems in
/// ExLibris/Views/Components.swift. Problems show in the player bar's message, as there.
/// </summary>
public static class ItemMenu
{
    private static AppState State => AppServices.State;
    private static Player Player => AppServices.Player;

    /// <summary>Gives <paramref name="element"/> the menu, for whatever <paramref name="target"/> says it shows when opened.</summary>
    public static void Attach(FrameworkElement element, Func<MenuTarget?> target)
    {
        var flyout = new MenuFlyout();
        flyout.Opening += (_, _) =>
        {
            flyout.Items.Clear();
            if (target() is { } t) Fill(flyout.Items, t, element);
        };
        element.ContextFlyout = flyout;
        // Debug aid: --menu-first opens the menu of the first book on screen, 8 seconds after launch.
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

    private static readonly bool OpenFirstForTesting = Environment.GetCommandLineArgs().Contains("--menu-first");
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

        // Read and Play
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

        // Where to go
        items.Add(Item(isPodcast ? "View Podcast" : "View Book", isPodcast ? "" : "", () => Navigation.OpenItem(item)));
        if (!isPodcast)
        {
            items.Add(Item("View Author", "", () => _ = ViewAuthorAsync(item, anchor)));
            if (item.Media.Metadata.Series.Count > 0 || !string.IsNullOrEmpty(item.Media.Metadata.SeriesName))
                items.Add(Item("View Series", "", () => _ = ViewSeriesAsync(item, anchor)));
        }
        Separate(items);

        // Downloads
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

        // Progress
        if (!wholePodcast)
        {
            var finished = progress?.IsFinished == true;
            items.Add(Item(finished ? "Mark as Not Finished" : "Mark as Finished", finished ? "" : "",
                () => Run(finished ? "mark it as not finished" : "mark it as finished", () => State.SetFinishedAsync(id, episodeId, !finished))));
            // Offered for the loaded book too: the player only saves (and so un-hides it) once you
            // play or move in it again.
            if (progress is { IsFinished: false, CurrentTime: > 0 } && !State.IsHiddenFromContinueListening(id, episodeId))
                items.Add(Item("Hide from Continue Listening", "",
                    () => Run("hide it from Continue Listening", () => State.HideFromContinueListeningAsync(id, episodeId))));
            if (progress is not null && !isCurrent)
                items.Add(Item("Reset Progress…", "", () => _ = ConfirmResetAsync(item, episodeId, anchor)));
        }

        while (items.Count > 0 && items[^1] is MenuFlyoutSeparator) items.RemoveAt(items.Count - 1);
    }

    private static MenuFlyoutItem Item(string text, string glyph, Action action)
    {
        var item = new MenuFlyoutItem { Text = text, Icon = new FontIcon { Glyph = glyph } };
        item.Click += (_, _) => action();
        return item;
    }

    private static void Separate(IList<MenuFlyoutItemBase> items)
    {
        if (items.Count > 0 && items[^1] is not MenuFlyoutSeparator) items.Add(new MenuFlyoutSeparator());
    }

    /// <summary>Runs an action, showing what went wrong in the player bar.</summary>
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

    /// <summary>The book's author; with several, a little menu to pick one.</summary>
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

    /// <summary>The book's series; with several, a little menu to pick one.</summary>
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
            Content = "Your position and finished status are removed on every device. This can't be undone.",
            PrimaryButtonText = "Reset Progress",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        Run("reset the progress", () => State.ResetProgressAsync(item.Id, episodeId));
    }
}
