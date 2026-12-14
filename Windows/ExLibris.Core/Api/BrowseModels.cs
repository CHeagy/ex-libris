using System.Text.Json.Serialization;

namespace ExLibris.Core.Api;

// Browsing a library by series, author, collection or playlist. Shapes follow Audiobookshelf 2.38,
// read the same forgiving way as ExLibris/API/BrowseAPI.swift. Required fields use [JsonRequired]
// rather than `required`, so the app's XAML can name these types in its templates.

/// <summary>A series with its books (minified, in reading order).</summary>
public sealed class SeriesSummary
{
    [JsonRequired] public string Id { get; init; } = "";
    [JsonRequired] public string Name { get; init; } = "";
    [JsonConverter(typeof(LossyListConverter<LibraryItem>))]
    public List<LibraryItem> Books { get; init; } = [];
    /// <summary>Milliseconds since 1970.</summary>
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

/// <summary>An author with their books in this library.</summary>
public sealed class AuthorDetail
{
    [JsonRequired] public string Id { get; init; } = "";
    [JsonRequired] public string Name { get; init; } = "";
    public string? Description { get; init; }
    public string? ImagePath { get; init; }
    [JsonConverter(typeof(LossyListConverter<LibraryItem>))]
    public List<LibraryItem> LibraryItems { get; init; } = [];
}

/// <summary>One of your own playlists: books in a book library, episodes in a podcast library.</summary>
public sealed class Playlist
{
    [JsonRequired] public string Id { get; init; } = "";
    [JsonRequired] public string Name { get; init; } = "";
    public string? Description { get; init; }
    [JsonConverter(typeof(LossyListConverter<PlaylistEntry>))]
    public List<PlaylistEntry> Items { get; init; } = [];

    public double TotalDuration => Items.Sum(e => e.Duration ?? 0);
}

public sealed class PlaylistEntry
{
    [JsonRequired] public string LibraryItemId { get; init; } = "";
    public string? EpisodeId { get; init; }
    public LibraryItem? LibraryItem { get; init; }
    public PodcastEpisode? Episode { get; init; }

    public string Key => MediaProgress.KeyFor(LibraryItemId, EpisodeId);
    public string Title => Episode?.DisplayTitle ?? LibraryItem?.Title ?? "Untitled";
    /// <summary>The author for a book; the podcast's name for an episode.</summary>
    public string? Subtitle => Episode is null ? LibraryItem?.Author : LibraryItem?.Media.Metadata.Title;
    public double? Duration => Episode?.TotalDuration ?? LibraryItem?.Media.Duration;

    public static PlaylistEntry For(LibraryItem book) => new() { LibraryItemId = book.Id, LibraryItem = book };
}

public sealed class PlaylistsPage
{
    [JsonConverter(typeof(LossyListConverter<Playlist>))]
    public List<Playlist> Results { get; init; } = [];
}

/// <summary>
/// A list of books shared by everyone who can see the library, made by an admin (unlike playlists,
/// which belong to one person). Books only: podcast libraries have none.
/// </summary>
public sealed class BookCollection
{
    [JsonRequired] public string Id { get; init; } = "";
    public string? LibraryId { get; init; }
    [JsonRequired] public string Name { get; init; } = "";
    public string? Description { get; init; }
    [JsonConverter(typeof(LossyListConverter<LibraryItem>))]
    public List<LibraryItem> Books { get; init; } = [];

    public double TotalDuration => Books.Sum(b => b.Media.Duration ?? 0);
}

public sealed class CollectionsPage
{
    [JsonConverter(typeof(LossyListConverter<BookCollection>))]
    public List<BookCollection> Results { get; init; } = [];
}
