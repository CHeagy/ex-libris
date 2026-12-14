using ExLibris.App.Services;
using ExLibris.Core.Api;
using ExLibris.Core.Text;

namespace ExLibris.App.Helpers;

public static class Cards
{
    public static IEnumerable<string> BookIds(List<LibraryItem> books) => books.Select(b => b.Id);

    public static string SeriesStatus(List<LibraryItem> books)
    {
        var finished = books.Count(b => AppServices.State.Progress(b.Id)?.IsFinished == true);
        if (finished > 0 && finished == books.Count) return "Finished";
        if (finished > 0) return $"{finished} of {books.Count} finished";
        return TextFormat.Count(books.Count, "book");
    }

    public static string BookCount(int? count) => count is { } n ? TextFormat.Count(n, "book") : "";

    public static bool HasText(string? text) => !string.IsNullOrEmpty(text);

    public static string SeriesLabel(string name, string? sequence) => string.IsNullOrEmpty(sequence) ? name : $"{name} #{sequence}";
}
