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
    /// <summary>Raised when a book (or podcast) should be shown. The book page arrives in step 3.</summary>
    public static event Action<LibraryItem>? ItemRequested;

    /// <summary>Raised when a page should be shown, with what to pass it.</summary>
    public static event Action<Type, object?>? PageRequested;

    public static void OpenItem(LibraryItem item) => ItemRequested?.Invoke(item);

    public static void OpenSeries(string id, string libraryId, string name) =>
        PageRequested?.Invoke(typeof(SeriesDetailPage), new SeriesTarget(id, libraryId, name));

    public static void OpenAuthor(string id) => PageRequested?.Invoke(typeof(AuthorDetailPage), id);

    public static void OpenCollection(BookCollection collection) =>
        PageRequested?.Invoke(typeof(ListDetailPage), new ListTarget(collection.Id, false, collection.Name));

    public static void OpenPlaylist(Playlist playlist) =>
        PageRequested?.Invoke(typeof(ListDetailPage), new ListTarget(playlist.Id, true, playlist.Name));
}
