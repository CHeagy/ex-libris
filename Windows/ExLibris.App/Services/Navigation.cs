using ExLibris.App.Views;
using ExLibris.Core.Api;

namespace ExLibris.App.Services;

/// <summary>What a series page needs to show, before its books arrive.</summary>
public sealed record SeriesTarget(string Id, string LibraryId, string Name);

/// <summary>A collection or a playlist.</summary>
public sealed record ListTarget(string Id, bool IsPlaylist, string Name);

/// <summary>
/// Where pages ask to go somewhere else. The shell listens and shows the page.
/// Like Router.swift in the Apple apps.
/// </summary>
public static class Navigation
{
    /// <summary>Raised when a page should be shown, with what to pass it.</summary>
    public static event Action<Type, object?>? PageRequested;

    /// <summary>Asks for one of the sidebar's sections by its tag ("downloads"...).</summary>
    public static event Action<string>? SectionRequested;

    public static void ShowSection(string tag) => SectionRequested?.Invoke(tag);

    /// <summary>A book or podcast's page. It opens with what the card knew, then loads the rest.</summary>
    public static void OpenItem(LibraryItem item) => PageRequested?.Invoke(typeof(ItemPage), item);

    /// <summary>Reads a book's EPUB or PDF.</summary>
    public static void OpenReader(LibraryItem item) => PageRequested?.Invoke(typeof(ReaderPage), item);

    public static void OpenSeries(string id, string libraryId, string name) =>
        PageRequested?.Invoke(typeof(SeriesDetailPage), new SeriesTarget(id, libraryId, name));

    public static void OpenAuthor(string id) => PageRequested?.Invoke(typeof(AuthorDetailPage), id);

    public static void OpenCollection(BookCollection collection) =>
        PageRequested?.Invoke(typeof(ListDetailPage), new ListTarget(collection.Id, false, collection.Name));

    public static void OpenPlaylist(Playlist playlist) =>
        PageRequested?.Invoke(typeof(ListDetailPage), new ListTarget(playlist.Id, true, playlist.Name));
}
