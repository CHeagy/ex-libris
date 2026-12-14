using ExLibris.Core.Api;

namespace ExLibris.App.Services;

/// <summary>
/// Where pages ask to go somewhere else. The shell listens and shows the page.
/// Like Router.swift in the Apple apps.
/// </summary>
public static class Navigation
{
    /// <summary>Raised when a book (or podcast) should be shown. The book page arrives in step 3.</summary>
    public static event Action<LibraryItem>? ItemRequested;

    public static void OpenItem(LibraryItem item) => ItemRequested?.Invoke(item);
}
