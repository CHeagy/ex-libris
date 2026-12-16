using ExLibris.App.Views;
using ExLibris.Core.Api;

namespace ExLibris.App.Services;

public sealed record SeriesTarget(string Id, string LibraryId, string Name);

public sealed record ListTarget(string Id, bool IsPlaylist, string Name);

public static class Navigation
{
    public static event Action<Type, object?>? PageRequested;

    public static event Action<string>? SectionRequested;

    public static event Action? BackRequested;

    public static event Action? CanGoBackChanged;

    public static bool CanGoBack { get; private set; }

    public static void GoBack() => BackRequested?.Invoke();

    internal static void SetCanGoBack(bool value)
    {
        if (CanGoBack == value) return;
        CanGoBack = value;
        CanGoBackChanged?.Invoke();
    }

    public static void ShowSection(string tag) => SectionRequested?.Invoke(tag);

    public static void OpenItem(LibraryItem item) => PageRequested?.Invoke(typeof(ItemPage), item);

    public static void OpenReader(LibraryItem item) => PageRequested?.Invoke(typeof(ReaderPage), item);

    public static void EditItem(LibraryItem item) => PageRequested?.Invoke(typeof(EditItemPage), item);

    public static void OpenSeries(string id, string libraryId, string name) =>
        PageRequested?.Invoke(typeof(SeriesDetailPage), new SeriesTarget(id, libraryId, name));

    public static void OpenAuthor(string id) => PageRequested?.Invoke(typeof(AuthorDetailPage), id);

    public static void OpenCollection(BookCollection collection) =>
        PageRequested?.Invoke(typeof(ListDetailPage), new ListTarget(collection.Id, false, collection.Name));

    public static void OpenPlaylist(Playlist playlist) =>
        PageRequested?.Invoke(typeof(ListDetailPage), new ListTarget(playlist.Id, true, playlist.Name));
}
