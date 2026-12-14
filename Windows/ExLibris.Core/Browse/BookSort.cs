using System.Globalization;
using ExLibris.Core.Api;

namespace ExLibris.Core.Browse;

/// <summary>The orders the Books list can be in. Mirrors BooksGrid.Sort in LibraryView.swift.</summary>
public enum BookSort { Title, Author, Added, Duration }

public static class BookSorts
{
    public static readonly BookSort[] All = [BookSort.Title, BookSort.Author, BookSort.Added, BookSort.Duration];

    public static string Label(this BookSort sort) => sort switch
    {
        BookSort.Title => "Title",
        BookSort.Author => "Author",
        BookSort.Added => "Recently Added",
        BookSort.Duration => "Length",
        _ => sort.ToString(),
    };

    /// <summary>The server's name for the order.</summary>
    public static string Key(this BookSort sort) => sort switch
    {
        BookSort.Title => "media.metadata.title",
        BookSort.Author => "media.metadata.authorName",
        BookSort.Added => "addedAt",
        BookSort.Duration => "media.duration",
        _ => "media.metadata.title",
    };

    public static bool Descending(this BookSort sort) => sort == BookSort.Added;

    public static BookSort Parse(string? text) => Enum.TryParse<BookSort>(text, ignoreCase: true, out var s) ? s : BookSort.Title;

    /// <summary>"Book 2" before "Book 10", ignoring case, in the reader's language.</summary>
    private static readonly StringComparer Natural =
        StringComparer.Create(CultureInfo.CurrentCulture, CompareOptions.IgnoreCase | CompareOptions.NumericOrdering);

    /// <summary>The same order the server uses, for lists sorted on this PC (filtered results).</summary>
    public static IEnumerable<LibraryItem> Sorted(this BookSort sort, IEnumerable<LibraryItem> items) => sort switch
    {
        BookSort.Title => items.OrderBy(i => SortKey(i.Title), Natural),
        BookSort.Author => items.OrderBy(i => i.Author ?? "", Natural),
        BookSort.Added => items.OrderByDescending(i => i.AddedAt ?? 0),
        BookSort.Duration => items.OrderBy(i => i.Media.Duration ?? 0),
        _ => items,
    };

    /// <summary>Titles sort without a leading "The", "A" or "An", as Audiobookshelf does.</summary>
    public static string SortKey(string title)
    {
        foreach (var prefix in new[] { "The ", "A ", "An " })
            if (title.StartsWith(prefix, StringComparison.Ordinal)) return title[prefix.Length..];
        return title;
    }
}
