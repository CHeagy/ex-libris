using System.Globalization;
using ExLibris.Core.Api;

namespace ExLibris.Core.Browse;

public enum ProgressFilter { Any, InProgress, NotStarted, Finished }

public sealed record BookFilter(ProgressFilter Progress = ProgressFilter.Any, string? Genre = null, string? Narrator = null)
{
    public bool IsActive => Progress != ProgressFilter.Any || Genre is not null || Narrator is not null;

    public bool Matches(LibraryItem item, Func<string, MediaProgress?> progressOf)
    {
        if (Genre is not null && !Genres(item).Contains(Genre)) return false;
        if (Narrator is not null && !Narrators(item).Contains(Narrator)) return false;
        var p = progressOf(item.Id);
        return Progress switch
        {
            ProgressFilter.Finished => p?.IsFinished == true,
            ProgressFilter.InProgress => p is { IsFinished: false, CurrentTime: > 0 },
            ProgressFilter.NotStarted => p is null || (!p.IsFinished && p.CurrentTime <= 0),
            _ => true,
        };
    }

    public static string Label(ProgressFilter progress) => progress switch
    {
        ProgressFilter.InProgress => "In Progress",
        ProgressFilter.NotStarted => "Not Started",
        ProgressFilter.Finished => "Finished",
        _ => "Any Progress",
    };

    public static IEnumerable<string> Genres(LibraryItem item) => Split(item.Media.Metadata.Genres);

    public static IEnumerable<string> Narrators(LibraryItem item) => Split([item.Media.Metadata.NarratorName ?? ""]);

    private static IEnumerable<string> Split(IEnumerable<string> values) =>
        values.SelectMany(v => v.Split(',')).Select(v => v.Trim()).Where(v => v.Length > 0);

    public static List<string> Options(IEnumerable<LibraryItem> items, Func<LibraryItem, IEnumerable<string>> values) =>
        items.SelectMany(values).Distinct()
            .Order(StringComparer.Create(CultureInfo.CurrentCulture, CompareOptions.IgnoreCase | CompareOptions.NumericOrdering))
            .ToList();
}
