using System.Text.Json.Serialization;

namespace ExLibris.Core.Api;

public sealed class SeriesSummary
{
    [JsonRequired] public string Id { get; init; } = "";
    [JsonRequired] public string Name { get; init; } = "";
    [JsonConverter(typeof(LossyListConverter<LibraryItem>))]
    public List<LibraryItem> Books { get; init; } = [];
    public double? AddedAt { get; init; }
}

public sealed class SeriesPage
{
    [JsonConverter(typeof(LossyListConverter<SeriesSummary>))]
    public List<SeriesSummary> Results { get; init; } = [];
    public int Total { get; init; }
}

public sealed class AuthorSummary
{
    [JsonRequired] public string Id { get; init; } = "";
    [JsonRequired] public string Name { get; init; } = "";
    public int? NumBooks { get; init; }
    public string? ImagePath { get; init; }
}

public sealed class AuthorsResponse
{
    [JsonConverter(typeof(LossyListConverter<AuthorSummary>))]
    public List<AuthorSummary> Authors { get; init; } = [];
}

public sealed class AuthorDetail
{
    [JsonRequired] public string Id { get; init; } = "";
    [JsonRequired] public string Name { get; init; } = "";
    public string? Description { get; init; }
    public string? ImagePath { get; init; }
    [JsonConverter(typeof(LossyListConverter<LibraryItem>))]
    public List<LibraryItem> LibraryItems { get; init; } = [];
}

public sealed class Playlist
{
    [JsonRequired] public string Id { get; init; } = "";
    [JsonRequired] public string Name { get; init; } = "";
    public string? Description { get; init; }
    [JsonConverter(typeof(LossyListConverter<PlaylistEntry>))]
    public List<PlaylistEntry> Items { get; init; } = [];

    public double TotalDuration => Items.Sum(e => e.Duration ?? 0);

    public bool Contains(PlaylistItemRef item) => Items.Any(e => e.Ref == item);
}

public sealed record PlaylistItemRef(
    string LibraryItemId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? EpisodeId = null);

public sealed class PlaylistEntry
{
    [JsonRequired] public string LibraryItemId { get; init; } = "";
    public string? EpisodeId { get; init; }
    public LibraryItem? LibraryItem { get; init; }
    public PodcastEpisode? Episode { get; init; }

    public string Key => MediaProgress.KeyFor(LibraryItemId, EpisodeId);
    public PlaylistItemRef Ref => new(LibraryItemId, EpisodeId);
    public string Title => Episode?.DisplayTitle ?? LibraryItem?.Title ?? "Untitled";
    public string? Subtitle => Episode is null ? LibraryItem?.Author : LibraryItem?.Media.Metadata.Title;
    public double? Duration => Episode?.TotalDuration ?? LibraryItem?.Media.Duration;

    public static PlaylistEntry For(LibraryItem book) => new() { LibraryItemId = book.Id, LibraryItem = book };
}

public sealed class PlaylistsPage
{
    [JsonConverter(typeof(LossyListConverter<Playlist>))]
    public List<Playlist> Results { get; init; } = [];
}

public sealed class BookCollection
{
    [JsonRequired] public string Id { get; init; } = "";
    public string? LibraryId { get; init; }
    [JsonRequired] public string Name { get; init; } = "";
    public string? Description { get; init; }
    [JsonConverter(typeof(LossyListConverter<LibraryItem>))]
    public List<LibraryItem> Books { get; init; } = [];

    public double TotalDuration => Books.Sum(b => b.Media.Duration ?? 0);

    public bool Contains(string bookId) => Books.Any(b => b.Id == bookId);
}

public sealed class CollectionsPage
{
    [JsonConverter(typeof(LossyListConverter<BookCollection>))]
    public List<BookCollection> Results { get; init; } = [];
}
