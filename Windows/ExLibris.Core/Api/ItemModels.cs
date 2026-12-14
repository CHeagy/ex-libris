using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace ExLibris.Core.Api;

public sealed class LibraryItem
{
    [JsonRequired] public string Id { get; init; } = "";
    public string? LibraryId { get; init; }
    [JsonRequired] public string MediaType { get; init; } = "";
    [JsonRequired] public Media Media { get; init; } = null!;
    public double? AddedAt { get; init; }
    public PodcastEpisode? RecentEpisode { get; init; }

    [JsonIgnore] public bool IsPodcast => MediaType == "podcast";
    [JsonIgnore] public string Title => BookTitle.Clean(Media.Metadata.Title ?? "Untitled", IsAbridged);
    [JsonIgnore] public string? Author => Media.Metadata.AuthorName ?? Media.Metadata.Author;

    [JsonIgnore]
    public bool IsAbridged
    {
        get
        {
            var meta = Media.Metadata;
            if (meta.Abridged == true) return true;
            var hints = new[] { meta.Subtitle, meta.SeriesName }.Concat(meta.Series.Select(s => s.Name));
            return hints.Any(h => h is not null && Regex.IsMatch(h, @"\babridged\b", RegexOptions.IgnoreCase));
        }
    }

    [JsonIgnore]
    public bool IsInSeries => !string.IsNullOrEmpty(Media.Metadata.SeriesName) || Media.Metadata.Series.Count > 0;
}

public sealed class Media
{
    public required Metadata Metadata { get; init; }
    public string? CoverPath { get; init; }
    public double? Duration { get; init; }

    [JsonConverter(typeof(LossyListConverter<Chapter>))]
    public List<Chapter> Chapters { get; init; } = [];

    [JsonConverter(typeof(LossyListConverter<PodcastEpisode>))]
    public List<PodcastEpisode> Episodes { get; init; } = [];

    [JsonConverter(typeof(LossyListConverter<AudioTrack>))]
    public List<AudioTrack> Tracks { get; init; } = [];

    public int? NumTracks { get; init; }
    public int? NumEpisodes { get; init; }

    [JsonConverter(typeof(LossyListConverter<string>))]
    public List<string> Tags { get; init; } = [];

    public EbookFile? EbookFile { get; init; }
    public string? EbookFormat { get; init; }

    [JsonIgnore] public string? EbookKind => (EbookFile?.EbookFormat ?? EbookFormat)?.ToLowerInvariant();
    [JsonIgnore] public bool HasAudio => (NumTracks ?? Tracks.Count) > 0 || (Duration ?? 0) > 0;
}

public sealed class EbookFile
{
    public string? Ino { get; init; }
    public string? EbookFormat { get; init; }
    public FileMetadata? Metadata { get; init; }

    public sealed class FileMetadata
    {
        public string? Filename { get; init; }
        public double? Size { get; init; }
    }
}

public sealed class Metadata
{
    public string? Title { get; init; }
    public string? Subtitle { get; init; }
    public string? AuthorName { get; init; }
    public string? Author { get; init; }
    public string? NarratorName { get; init; }
    public string? SeriesName { get; init; }
    public string? Description { get; init; }

    [JsonConverter(typeof(LossyListConverter<string>))]
    public List<string> Genres { get; init; } = [];

    public bool? Abridged { get; init; }
    public bool? Explicit { get; init; }

    [JsonConverter(typeof(LossyListConverter<string>))]
    public List<string> Narrators { get; init; } = [];

    [JsonConverter(typeof(FlexibleStringConverter))]
    public string? PublishedYear { get; init; }

    public string? Publisher { get; init; }
    public string? Isbn { get; init; }
    public string? Asin { get; init; }
    public string? Language { get; init; }

    [JsonConverter(typeof(LossyListConverter<AuthorRef>))]
    public List<AuthorRef> Authors { get; init; } = [];

    [JsonConverter(typeof(SeriesListConverter))]
    public List<SeriesRef> Series { get; init; } = [];
}

public sealed class SeriesRef
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    [JsonConverter(typeof(FlexibleStringConverter))]
    public string? Sequence { get; init; }
}

public sealed class SeriesListConverter : JsonConverter<List<SeriesRef>>
{
    public override bool HandleNull => true;

    public override List<SeriesRef> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.StartObject)
        {
            using var doc = JsonDocument.ParseValue(ref reader);
            try { return doc.RootElement.Deserialize<SeriesRef>(options) is { } one ? [one] : []; }
            catch (JsonException) { return []; }
        }
        return new LossyListConverter<SeriesRef>().Read(ref reader, typeToConvert, options);
    }

    public override void Write(Utf8JsonWriter writer, List<SeriesRef> value, JsonSerializerOptions options) =>
        JsonSerializer.Serialize(writer, value.AsEnumerable(), options);
}

public sealed class AuthorRef
{
    public required string Id { get; init; }
    public required string Name { get; init; }
}

public sealed class PodcastEpisode
{
    [JsonRequired] public string Id { get; init; } = "";
    public string? LibraryItemId { get; init; }
    public string? Title { get; init; }
    public string? Subtitle { get; init; }
    public string? Description { get; init; }
    public double? PublishedAt { get; init; }
    [JsonConverter(typeof(FlexibleStringConverter))]
    public string? Season { get; init; }
    [JsonConverter(typeof(FlexibleStringConverter))]
    public string? Episode { get; init; }
    public double? Duration { get; init; }
    public EpisodeAudioFile? AudioFile { get; init; }
    public AudioTrack? AudioTrack { get; init; }

    [JsonIgnore] public string DisplayTitle => Title ?? "Episode";
    [JsonIgnore] public double? TotalDuration => Duration ?? AudioFile?.Duration;

    public sealed class EpisodeAudioFile
    {
        public double? Duration { get; init; }
    }
}

public sealed class Chapter
{
    [JsonRequired] public int Id { get; init; }
    [JsonRequired] public double Start { get; init; }
    [JsonRequired] public double End { get; init; }
    [JsonRequired] public string Title { get; init; } = "";

    [JsonIgnore] public double Length => Math.Max(0, End - Start);
}

public sealed class AudioTrack
{
    public int? Index { get; init; }
    public required double StartOffset { get; init; }
    public required double Duration { get; init; }
    public string? Title { get; init; }
    public required string ContentUrl { get; init; }
    public string? MimeType { get; init; }
    public TrackFileMetadata? Metadata { get; init; }

    public sealed class TrackFileMetadata
    {
        public string? Filename { get; init; }
        public string? Ext { get; init; }
        public double? Size { get; init; }
    }
}

public sealed class LibraryItemsResponse
{
    [JsonConverter(typeof(LossyListConverter<LibraryItem>))]
    public List<LibraryItem> Results { get; init; } = [];
    public int Total { get; init; }
}

public sealed class ItemsInProgressResponse
{
    [JsonConverter(typeof(LossyListConverter<LibraryItem>))]
    public List<LibraryItem> LibraryItems { get; init; } = [];
}

public sealed class SearchResponse
{
    [JsonConverter(typeof(LossyListConverter<Hit>))]
    public List<Hit> Book { get; init; } = [];
    [JsonConverter(typeof(LossyListConverter<Hit>))]
    public List<Hit> Podcast { get; init; } = [];

    [JsonIgnore] public IEnumerable<LibraryItem> Items => Book.Concat(Podcast).Select(h => h.LibraryItem);

    public sealed class Hit
    {
        public required LibraryItem LibraryItem { get; init; }
    }
}

[JsonConverter(typeof(HomeShelfConverter))]
public sealed class HomeShelf
{
    public string Id { get; init; } = "";
    public string Label { get; init; } = "";
    public string Type { get; init; } = "";
    public List<LibraryItem> Items { get; init; } = [];
}

public sealed class HomeShelfConverter : JsonConverter<HomeShelf>
{
    public override HomeShelf Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var doc = JsonDocument.ParseValue(ref reader);
        var root = doc.RootElement;
        string Text(string name) =>
            root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()!
                : throw new JsonException($"Shelf without {name}");
        var type = Text("type");
        var items = new List<LibraryItem>();
        if (type is "book" or "podcast" or "episode" && root.TryGetProperty("entities", out var entities)
            && entities.ValueKind == JsonValueKind.Array)
        {
            foreach (var e in entities.EnumerateArray())
            {
                try { if (e.Deserialize<LibraryItem>(options) is { } item) items.Add(item); }
                catch (JsonException) { }
            }
        }
        return new HomeShelf { Id = Text("id"), Label = Text("label"), Type = type, Items = items };
    }

    public override void Write(Utf8JsonWriter writer, HomeShelf value, JsonSerializerOptions options) =>
        throw new NotSupportedException();
}

public static partial class BookTitle
{
    private static readonly Regex[] UnabridgedPatterns =
    [
        new(@"\s*[\(\[]\s*unabridged[^\)\]]*[\)\]]", RegexOptions.IgnoreCase),
        new(@"\s*[-–—:,]\s*unabridged(\s+(edition|version|audiobook))?\s*$", RegexOptions.IgnoreCase),
        new(@"\s+unabridged(\s+(edition|version|audiobook))?\s*$", RegexOptions.IgnoreCase),
    ];

    public static string Clean(string raw, bool abridged = false)
    {
        var title = raw;
        foreach (var pattern in UnabridgedPatterns) title = pattern.Replace(title, "");
        title = title.Trim(' ', '\t', ':', '-', '–', '—', ',');
        if (title.Length == 0) title = raw;
        if (abridged && !title.Contains("abridged", StringComparison.OrdinalIgnoreCase)) title += " (Abridged)";
        return title;
    }
}

[JsonConverter(typeof(HomeShelfListConverter))]
public sealed class HomeShelfList : List<HomeShelf>
{
    public HomeShelfList() { }
    public HomeShelfList(IEnumerable<HomeShelf> shelves) : base(shelves) { }
}

public sealed class HomeShelfListConverter : JsonConverter<HomeShelfList>
{
    public override HomeShelfList Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        new(new LossyListConverter<HomeShelf>().Read(ref reader, typeof(List<HomeShelf>), options));

    public override void Write(Utf8JsonWriter writer, HomeShelfList value, JsonSerializerOptions options) =>
        throw new NotSupportedException();
}
