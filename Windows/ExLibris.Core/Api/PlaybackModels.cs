using System.Text.Json.Serialization;

namespace ExLibris.Core.Api;

/// <summary>How the server is sending the audio. Transcoded streams need the sign-in token.</summary>
public enum PlayMethod { DirectPlay = 0, DirectStream = 1, Transcode = 2, Local = 3 }

/// <summary>
/// A playback session: what to stream and where you are. Opened by
/// <c>POST api/items/:id/play</c>; progress is sent to it with sync and close.
/// </summary>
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

/// <summary>Which device is playing, as the server's sessions list shows it.</summary>
public sealed record DeviceInfo(string DeviceId, string ClientName, string ClientVersion, string Manufacturer, string Model);
