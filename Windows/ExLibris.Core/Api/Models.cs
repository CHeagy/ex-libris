using System.Text.Json.Serialization;

namespace ExLibris.Core.Api;

public sealed class LoginResponse
{
    public required User User { get; init; }
    public string? UserDefaultLibraryId { get; init; }
}

public sealed class User
{
    public required string Id { get; init; }
    public required string Username { get; init; }
    public string? Type { get; init; }

    [JsonConverter(typeof(LossyListConverter<MediaProgress>))]
    public List<MediaProgress> MediaProgress { get; init; } = [];

    [JsonConverter(typeof(LossyListConverter<Playback.Bookmark>))]
    public List<Playback.Bookmark>? Bookmarks { get; init; }

    public string? AccessToken { get; init; }
    public string? RefreshToken { get; init; }
    public string? Token { get; init; }
    public UserPermissions? Permissions { get; init; }
}

public sealed class UserPermissions
{
    public bool? Update { get; init; }
    public bool? Upload { get; init; }
    public bool? Delete { get; init; }
    public bool? Download { get; init; }
    public bool? AccessExplicitContent { get; init; }
}

internal sealed class TokensResponse
{
    public TokensUser? User { get; init; }

    internal sealed class TokensUser
    {
        public string? AccessToken { get; init; }
        public string? RefreshToken { get; init; }
    }
}

public sealed class Library
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string MediaType { get; init; }
    public string? Icon { get; init; }

    public bool IsPodcastLibrary => MediaType == "podcast";
}

public sealed class LibrariesResponse
{
    [JsonConverter(typeof(LossyListConverter<Library>))]
    public List<Library> Libraries { get; init; } = [];
}

public sealed class MediaProgress
{
    public string? Id { get; init; }
    public required string LibraryItemId { get; init; }
    public string? EpisodeId { get; init; }
    public double? Duration { get; init; }
    public double Progress { get; init; }
    public double CurrentTime { get; init; }
    public bool IsFinished { get; init; }
    public double? LastUpdate { get; init; }
    public bool? HideFromContinueListening { get; init; }
    public string? EbookLocation { get; init; }
    public double? EbookProgress { get; init; }

    [JsonIgnore] public string Key => KeyFor(LibraryItemId, EpisodeId);

    public static string KeyFor(string itemId, string? episodeId) =>
        episodeId is null ? itemId : $"{itemId}-{episodeId}";
}
