using ExLibris.Core.Api;
using ExLibris.Core.Diagnostics;
using ExLibris.Core.Downloads;

namespace ExLibris.App.Services;

/// <summary>Download and Remove, as the book page and the Downloads page offer them.</summary>
public static class DownloadActions
{
    private static DownloadManager Downloads => AppServices.Downloads;
    private static EbookFiles Ebooks => AppServices.Ebooks;

    /// <summary>
    /// Downloads a book's audio, or for a book with no audio its e-book, and keeps the cover with it
    /// so it shows with no connection.
    /// </summary>
    public static async Task StartAsync(string itemId, string? episodeId = null)
    {
        var item = await AppServices.Api.ItemAsync(itemId);
        if (episodeId is null && item.Media.Tracks.Count == 0)
        {
            if (!EbookFiles.CanRead(item)) throw new InvalidOperationException("This book has nothing to download.");
            await KeepCoverAsync(itemId);
            await Ebooks.FileAsync(item);
            return;
        }
        Downloads.Download(item, episodeId);
        await KeepCoverAsync(itemId);
    }

    /// <summary>
    /// Takes a download off this PC. If it's playing, playback carries on by streaming (or stops
    /// when the server can't be reached).
    /// </summary>
    public static async Task RemoveAsync(string itemId, string? episodeId = null)
    {
        var player = AppServices.Player;
        if (player.IsCurrent(itemId, episodeId) && player.IsPlayingDownload && !await player.SwitchToStreamingAsync())
            await player.StopAsync();
        if (Downloads.Record(itemId, episodeId) is not null) await Downloads.CancelOrRemoveAsync(itemId, episodeId);
        else if (episodeId is null) Ebooks.Remove(itemId);
        if (!Downloads.HasAnyDownload(itemId) && !Ebooks.IsSaved(itemId))
        {
            try { File.Delete(Downloads.CoverFile(itemId)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    private static async Task KeepCoverAsync(string itemId)
    {
        try
        {
            await CoverLoader.GetAsync(itemId);
            if (CoverLoader.SavedFile(itemId) is { } file) Downloads.KeepCover(itemId, await File.ReadAllBytesAsync(file));
        }
        catch (Exception e)
        {
            Log.Error("Couldn't keep the cover with the download", e);
        }
    }

    /// <summary>What a card needs to show a download when the server can't be reached.</summary>
    public static LibraryItem ToItem(DownloadRecord record) => new()
    {
        Id = record.ItemId,
        MediaType = record.EpisodeId is null ? "book" : "podcast",
        Media = new Media
        {
            Duration = record.Duration,
            Chapters = record.Chapters,
            Metadata = new Metadata { Title = record.Title, AuthorName = record.Author, Series = record.Series },
        },
    };

    public static LibraryItem ToItem(SavedEbook book) => new()
    {
        Id = book.ItemId,
        MediaType = "book",
        Media = new Media
        {
            EbookFormat = book.Format,
            Metadata = new Metadata { Title = book.Title, AuthorName = book.Author },
        },
    };
}
