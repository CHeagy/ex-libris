using System.Text.Json.Serialization;

namespace ExLibris.Core.Api;

// Shapes of the server's answers (Audiobookshelf 2.38). Fields that can be missing are nullable;
// lists are read with LossyListConverter so one odd entry is skipped rather than failing the page.

// ---- Signing in ----

public sealed class LoginResponse
{
    public required User User { get; init; }
    public string? UserDefaultLibraryId { get; init; }
}

public sealed class User
{
    public required string Id { get; init; }
    public required string Username { get; init; }
    /// <summary>"root", "admin", "user" or "guest".</summary>
    public string? Type { get; init; }

    [JsonConverter(typeof(LossyListConverter<MediaProgress>))]
    public List<MediaProgress> MediaProgress { get; init; } = [];

    /// <summary>Your bookmarks in every book; null when the server didn't send them.</summary>
    [JsonConverter(typeof(LossyListConverter<Playback.Bookmark>))]
    public List<Playback.Bookmark>? Bookmarks { get; init; }

    /// <summary>JWT access token (server 2.26+). Short lived; refreshed with <see cref="RefreshToken"/>.</summary>
    public string? AccessToken { get; init; }
    /// <summary>Only returned when signing in sends "x-return-tokens: true".</summary>
    public string? RefreshToken { get; init; }
    /// <summary>Older servers' token, which doesn't expire.</summary>
    public string? Token { get; init; }
    public UserPermissions? Permissions { get; init; }
}

public sealed class UserPermissions
{
    /// <summary>May edit books' details.</summary>
    public bool? Update { get; init; }
    /// <summary>May upload, which includes setting a book's cover.</summary>
    public bool? Upload { get; init; }
    /// <summary>May delete, which includes deleting collections.</summary>
    public bool? Delete { get; init; }
    public bool? Download { get; init; }
}

/// <summary>What auth/refresh answers: just the tokens are needed.</summary>
internal sealed class TokensResponse
{
    public TokensUser? User { get; init; }

    internal sealed class TokensUser
    {
        public string? AccessToken { get; init; }
        public string? RefreshToken { get; init; }
    }
}

// ---- Libraries ----

public sealed class Library
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    /// <summary>"book" or "podcast".</summary>
    public required string MediaType { get; init; }
    public string? Icon { get; init; }

    public bool IsPodcastLibrary => MediaType == "podcast";
}

public sealed class LibrariesResponse
{
    [JsonConverter(typeof(LossyListConverter<Library>))]
    public List<Library> Libraries { get; init; } = [];
}

// ---- Progress ----

public sealed class MediaProgress
{
    /// <summary>The progress record's own id (needed to delete it). Null for progress made on this PC.</summary>
    public string? Id { get; init; }
    public required string LibraryItemId { get; init; }
    public string? EpisodeId { get; init; }
    public double? Duration { get; init; }
    public double Progress { get; init; }
    public double CurrentTime { get; init; }
    public bool IsFinished { get; init; }
    /// <summary>Milliseconds since 1970.</summary>
    public double? LastUpdate { get; init; }
    /// <summary>Taken off Continue Listening. Null for progress made on this PC.</summary>
    public bool? HideFromContinueListening { get; init; }
    /// <summary>Where you are in the book's EPUB (a CFI) or PDF (a page number).</summary>
    public string? EbookLocation { get; init; }
    public double? EbookProgress { get; init; }

    [JsonIgnore] public string Key => KeyFor(LibraryItemId, EpisodeId);

    public static string KeyFor(string itemId, string? episodeId) =>
        episodeId is null ? itemId : $"{itemId}-{episodeId}";
}
