using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using ExLibris.App.Services;
using ExLibris.Core.Api;
using ExLibris.Core.Diagnostics;
using ExLibris.Core.Downloads;
using ExLibris.Core.Text;

namespace ExLibris.App.ViewModels;

/// <summary>One download on the Downloads page: audio (finished, on its way or failed) or a saved e-book.</summary>
public sealed partial class DownloadRow : ObservableObject
{
    public required string Key { get; init; }
    public required string ItemId { get; init; }
    public string? EpisodeId { get; init; }
    public required string Title { get; init; }
    public required string Subtitle { get; init; }
    public bool IsEbook { get; init; }

    [ObservableProperty] public partial string Status { get; set; } = "";
    [ObservableProperty] public partial double Percent { get; set; }
    [ObservableProperty] public partial bool IsDownloading { get; set; }
    [ObservableProperty] public partial bool IsComplete { get; set; }
    [ObservableProperty] public partial bool IsFailed { get; set; }

    /// <summary>"Remove" for a finished download, "Cancel" for one on its way.</summary>
    public string RemoveLabel => IsDownloading ? "Cancel" : "Remove";
    partial void OnIsDownloadingChanged(bool value) => OnPropertyChanged(nameof(RemoveLabel));
}

/// <summary>Everything downloaded to this PC, with its size, and Remove. Mirrors DownloadsView.swift.</summary>
public sealed partial class DownloadsViewModel : ObservableObject
{
    private static DownloadManager Downloads => AppServices.Downloads;
    private static EbookFiles Ebooks => AppServices.Ebooks;

    public ObservableCollection<DownloadRow> Rows { get; } = [];

    [ObservableProperty] public partial string Summary { get; private set; } = "";
    [ObservableProperty] public partial bool IsEmpty { get; private set; }

    public void Attach()
    {
        Downloads.Changed += Refresh;
        Ebooks.Changed += Refresh;
        Refresh();
    }

    public void Detach()
    {
        Downloads.Changed -= Refresh;
        Ebooks.Changed -= Refresh;
    }

    /// <summary>Updates rows in place while downloads move along; rebuilds the list when one comes or goes.</summary>
    private void Refresh()
    {
        var records = Downloads.All;
        var ebooks = Ebooks.Saved.Where(e => !Downloads.HasAnyDownload(e.ItemId)).ToList();
        var keys = records.Select(r => r.Key).Concat(ebooks.Select(e => "ebook-" + e.ItemId)).ToList();
        if (!keys.SequenceEqual(Rows.Select(r => r.Key)))
        {
            Rows.Clear();
            foreach (var r in records)
                Rows.Add(new DownloadRow
                {
                    Key = r.Key, ItemId = r.ItemId, EpisodeId = r.EpisodeId, Title = r.Title,
                    Subtitle = TextFormat.Dot(r.PodcastTitle ?? r.Author, TextFormat.ShortDuration(r.Duration)),
                });
            foreach (var e in ebooks)
                Rows.Add(new DownloadRow
                {
                    Key = "ebook-" + e.ItemId, ItemId = e.ItemId, Title = e.Title, IsEbook = true,
                    Subtitle = TextFormat.Dot(e.Author, e.Format.ToUpperInvariant()),
                });
        }

        foreach (var row in Rows)
        {
            if (row.IsEbook)
            {
                var book = ebooks.FirstOrDefault(e => e.ItemId == row.ItemId);
                row.IsComplete = true;
                row.Status = book is null ? "" : $"E-book · {TextFormat.FileSize(book.Bytes)}";
                continue;
            }
            var record = records.First(r => r.Key == row.Key);
            row.IsComplete = record.IsComplete;
            row.IsFailed = record.State == DownloadState.Failed;
            row.IsDownloading = record.State == DownloadState.Downloading;
            row.Percent = (Downloads.Progress(record.ItemId, record.EpisodeId) ?? 0) * 100;
            row.Status = record.State switch
            {
                DownloadState.Completed => TextFormat.FileSize(record.Bytes),
                DownloadState.Failed => $"Failed: {record.ErrorMessage}",
                _ when Downloads.IsWaiting(record.ItemId, record.EpisodeId) =>
                    Preferences.DownloadsHeld ? "Waiting for an unmetered connection" : "Waiting for the server",
                _ => row.Percent > 0 ? $"Downloading · {row.Percent:0}%" : "Downloading…",
            };
        }

        var total = Downloads.TotalBytes + ebooks.Sum(e => e.Bytes);
        IsEmpty = Rows.Count == 0;
        Summary = IsEmpty ? "" : $"{TextFormat.Count(Rows.Count, "title")} · {TextFormat.FileSize(total)} on this PC";
    }

    public static async Task RemoveAsync(DownloadRow row)
    {
        try
        {
            await DownloadActions.RemoveAsync(row.ItemId, row.EpisodeId);
        }
        catch (Exception e)
        {
            Log.Error("Couldn't remove the download", e);
        }
    }

    public static void Retry(DownloadRow row) => Downloads.Retry(row.ItemId, row.EpisodeId);

    public async Task RemoveAllAsync()
    {
        foreach (var row in Rows.ToList()) await RemoveAsync(row);
    }

    /// <summary>Plays a download (from this PC), or opens a saved e-book's page.</summary>
    public static async Task PlayAsync(DownloadRow row)
    {
        if (row.IsEbook) Open(row);
        else await AppServices.Player.PlayAsync(row.ItemId, row.EpisodeId);
    }

    public static void Open(DownloadRow row)
    {
        LibraryItem item = Downloads.Record(row.ItemId, row.EpisodeId) is { } record
            ? DownloadActions.ToItem(record)
            : Ebooks.Saved.FirstOrDefault(e => e.ItemId == row.ItemId) is { } book ? DownloadActions.ToItem(book) : null!;
        if (item is not null) Navigation.OpenItem(item);
    }
}
