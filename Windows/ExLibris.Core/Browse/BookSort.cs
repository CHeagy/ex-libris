using System.Globalization;
using ExLibris.Core.Api;

namespace ExLibris.Core.Browse;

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

    private static readonly StringComparer Natural =
        StringComparer.Create(CultureInfo.CurrentCulture, CompareOptions.IgnoreCase | CompareOptions.NumericOrdering);

    public static IEnumerable<LibraryItem> Sorted(this BookSort sort, IEnumerable<LibraryItem> items) => sort switch
    {
        BookSort.Title => items.OrderBy(i => SortKey(i.Title), Natural),
        BookSort.Author => items.OrderBy(i => i.Author ?? "", Natural),
        BookSort.Added => items.OrderByDescending(i => i.AddedAt ?? 0),
        BookSort.Duration => items.OrderBy(i => i.Media.Duration ?? 0),
        _ => items,
    };

    public static string SortKey(string title)
    {
        foreach (var prefix in new[] { "The ", "A ", "An " })
            if (title.StartsWith(prefix, StringComparison.Ordinal)) return title[prefix.Length..];
        return title;
    }
}
