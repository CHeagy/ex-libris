using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ExLibris.Core.Api;

/// <summary>A book's details as the edit page shows them, and the PATCH body that saves them (as in EditAPI.swift).</summary>
public sealed class BookEdit
{
    public string Title { get; set; } = "";
    public string Subtitle { get; set; } = "";
    public List<string> Authors { get; set; } = [];
    public List<string> Narrators { get; set; } = [];
    public List<SeriesEntry> Series { get; set; } = [];
    public List<string> Genres { get; set; } = [];
    public List<string> Tags { get; set; } = [];
    public string PublishedYear { get; set; } = "";
    public string Publisher { get; set; } = "";
    public string Description { get; set; } = "";
    public string Isbn { get; set; } = "";
    public string Asin { get; set; } = "";
    public string Language { get; set; } = "";
    public bool Explicit { get; set; }
    public bool Abridged { get; set; }

    public sealed record SeriesEntry(string Name, string Sequence);

    public static BookEdit From(LibraryItem item)
    {
        var meta = item.Media.Metadata;
        return new BookEdit
        {
            Title = meta.Title ?? "",
            Subtitle = meta.Subtitle ?? "",
            Authors = meta.Authors.Count > 0 ? [.. meta.Authors.Select(a => a.Name)] : Split(meta.AuthorName ?? meta.Author),
            Narrators = meta.Narrators.Count > 0 ? [.. meta.Narrators] : Split(meta.NarratorName),
            Series = [.. meta.Series.Select(s => new SeriesEntry(s.Name, s.Sequence ?? ""))],
            Genres = [.. meta.Genres],
            Tags = [.. item.Media.Tags],
            PublishedYear = meta.PublishedYear ?? "",
            Publisher = meta.Publisher ?? "",
            Description = meta.Description ?? "",
            Isbn = meta.Isbn ?? "",
            Asin = meta.Asin ?? "",
            Language = meta.Language ?? "",
            Explicit = meta.Explicit ?? false,
            Abridged = meta.Abridged ?? false,
        };
    }

    /// <summary>Comma-separated text as a list: trimmed, blanks dropped, repeats (any case) dropped.</summary>
    public static List<string> Split(string? text)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return [.. (text ?? "").Split(',').Select(s => s.Trim()).Where(s => s.Length > 0 && seen.Add(s))];
    }

    public static string Join(IEnumerable<string> items) => string.Join(", ", items);

    public JsonObject ToBody()
    {
        static JsonNode? Text(string value) => value.Trim() is { Length: > 0 } t ? JsonValue.Create(t) : null;
        static JsonArray List(IEnumerable<string> items) =>
            new([.. items.Select(i => i.Trim()).Where(i => i.Length > 0).Select(i => (JsonNode?)JsonValue.Create(i))]);

        var metadata = new JsonObject
        {
            ["title"] = Text(Title),
            ["subtitle"] = Text(Subtitle),
            ["publishedYear"] = Text(PublishedYear),
            ["publisher"] = Text(Publisher),
            ["description"] = Text(Description),
            ["isbn"] = Text(Isbn),
            ["asin"] = Text(Asin),
            ["language"] = Text(Language),
            ["authors"] = new JsonArray([.. Authors.Select(a => a.Trim()).Where(a => a.Length > 0)
                .Select(a => (JsonNode?)new JsonObject { ["name"] = a })]),
            ["narrators"] = List(Narrators),
            ["series"] = new JsonArray([.. Series.Where(s => s.Name.Trim().Length > 0)
                .Select(s => (JsonNode?)new JsonObject { ["name"] = s.Name.Trim(), ["sequence"] = Text(s.Sequence) })]),
            ["genres"] = List(Genres),
            ["explicit"] = Explicit,
            ["abridged"] = Abridged,
        };
        return new JsonObject { ["tags"] = List(Tags), ["metadata"] = metadata };
    }
}

/// <summary>One result from a metadata provider such as Audible. Providers disagree on shapes, so this reads loosely.</summary>
public sealed class BookMatch
{
    public string? Title { get; init; }
    public string? Subtitle { get; init; }
    public string? Author { get; init; }
    public string? Narrator { get; init; }
    public string? Publisher { get; init; }
    public string? PublishedYear { get; init; }
    public string? Description { get; init; }
    public string? Cover { get; init; }
    public string? Isbn { get; init; }
    public string? Asin { get; init; }
    public string? Language { get; init; }
    public List<string> Genres { get; init; } = [];
    public List<string> Tags { get; init; } = [];
    public List<BookEdit.SeriesEntry> Series { get; init; } = [];
    public bool? Explicit { get; init; }
    public bool? Abridged { get; init; }

    public static List<BookMatch> ListFrom(JsonElement root) =>
        root.ValueKind == JsonValueKind.Array
            ? [.. root.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object).Select(From)]
            : [];

    public static BookMatch From(JsonElement e) => new()
    {
        Title = Text(e, "title"),
        Subtitle = Text(e, "subtitle"),
        Author = Text(e, "author"),
        Narrator = Text(e, "narrator"),
        Publisher = Text(e, "publisher"),
        PublishedYear = Text(e, "publishedYear"),
        Description = Text(e, "description"),
        Cover = Text(e, "cover"),
        Isbn = Text(e, "isbn"),
        Asin = Text(e, "asin"),
        Language = Text(e, "language"),
        Genres = Texts(e, "genres"),
        Tags = Texts(e, "tags"),
        Series = SeriesOf(e),
        Explicit = Flag(e, "explicit"),
        Abridged = Flag(e, "abridged"),
    };

    private static string? Text(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString()?.Trim() is { Length: > 0 } s ? s : null,
        JsonValueKind.Number => value.TryGetInt64(out var n) ? n.ToString(CultureInfo.InvariantCulture)
                                                              : value.GetDouble().ToString(CultureInfo.InvariantCulture),
        _ => null,
    };

    private static string? Text(JsonElement e, string name) => e.TryGetProperty(name, out var v) ? Text(v) : null;

    private static List<string> Texts(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v)) return [];
        if (v.ValueKind != JsonValueKind.Array) return BookEdit.Split(Text(v));
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return [.. v.EnumerateArray().Select(Text).OfType<string>().Where(seen.Add)];
    }

    private static List<BookEdit.SeriesEntry> SeriesOf(JsonElement e)
    {
        if (!e.TryGetProperty("series", out var v)) return [];
        if (v.ValueKind == JsonValueKind.Array)
            return [.. v.EnumerateArray().Where(s => s.ValueKind == JsonValueKind.Object)
                .Select(s => (Name: Text(s, "series"), Sequence: Text(s, "sequence")))
                .Where(s => s.Name is not null)
                .Select(s => new BookEdit.SeriesEntry(s.Name!, s.Sequence ?? ""))];
        return Text(v) is { } name ? [new BookEdit.SeriesEntry(name, "")] : [];
    }

    private static bool? Flag(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;
}

public sealed record MatchProvider(string Value, string Text);

public sealed record MatchProviders(List<MatchProvider> Books, List<MatchProvider> Covers)
{
    public static MatchProviders From(JsonElement root)
    {
        static List<MatchProvider> Read(JsonElement lists, string name) =>
            lists.ValueKind == JsonValueKind.Object && lists.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array
                ? [.. list.EnumerateArray()
                    .Where(p => p.ValueKind == JsonValueKind.Object)
                    .Select(p => (Value: p.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null,
                                  Text: p.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null))
                    .Where(p => !string.IsNullOrEmpty(p.Value))
                    .Select(p => new MatchProvider(p.Value!, p.Text ?? p.Value!))]
                : [];
        var lists = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("providers", out var p) ? p : default;
        return new MatchProviders(Read(lists, "books"), Read(lists, "booksCovers"));
    }
}
