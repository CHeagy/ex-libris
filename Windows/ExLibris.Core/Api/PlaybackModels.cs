using System.Text.Json.Serialization;

namespace ExLibris.Core.Api;

public enum PlayMethod { DirectPlay = 0, DirectStream = 1, Transcode = 2, Local = 3 }

public sealed class PlaybackSession
{
    [JsonRequired] public string Id { get; init; } = "";
    public string? LibraryItemId { get; init; }
    public string? EpisodeId { get; init; }
    public string? MediaType { get; init; }
    public string? DisplayTitle { get; init; }
    public string? DisplayAuthor { get; init; }
    public double Duration { get; init; }
    public PlayMethod? PlayMethod { get; init; }
    public double CurrentTime { get; init; }

    [JsonConverter(typeof(LossyListConverter<AudioTrack>))]
    public List<AudioTrack> AudioTracks { get; init; } = [];

    [JsonConverter(typeof(LossyListConverter<Chapter>))]
    public List<Chapter> Chapters { get; init; } = [];
}

public sealed record DeviceInfo(string DeviceId, string ClientName, string ClientVersion, string Manufacturer, string Model);
