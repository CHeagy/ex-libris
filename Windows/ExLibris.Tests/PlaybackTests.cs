using System.Net;
using System.Text.Json;
using ExLibris.Core.Api;
using ExLibris.Core.Playback;

namespace ExLibris.Tests;

public class PlaybackRequestTests
{
    private static readonly DeviceInfo Device = new("DEV1", "Ex Libris for Windows", "1.0", "Contoso", "Laptop");

    private static async Task<(AbsClient Client, FakeServer Server)> SignedIn(Func<FakeServer.Seen, HttpResponseMessage> answer)
    {
        var server = new FakeServer(s => s.Url.AbsolutePath == "/login" ? FakeServer.Json(FakeServer.LoginJson()) : answer(s));
        var t = new TestClient(server);
        await t.Client.LoginAsync("https://abs.example.com", "claire", "pw");
        server.Requests.Clear();
        return (t.Client, server);
    }

    private const string SessionJson = """
        {"id":"ses1","libraryItemId":"b1","displayTitle":"One","displayAuthor":"Ann","duration":7200,
         "playMethod":0,"currentTime":1234.5,
         "audioTracks":[{"index":2,"startOffset":3600,"duration":3600,"contentUrl":"/api/items/b1/file/2"},
                        {"index":1,"startOffset":0,"duration":3600,"contentUrl":"/api/items/b1/file/1"},
                        {"broken":true}],
         "chapters":[{"id":0,"start":0,"end":3600,"title":"One"},{"id":1,"start":3600,"end":7200,"title":"Two"}]}
        """;

    [Fact]
    public async Task Starting_playback_sends_the_device_and_formats_and_reads_the_session()
    {
        var (client, server) = await SignedIn(_ => FakeServer.Json(SessionJson));
        var session = await client.StartPlaybackAsync("b1", null, Device);

        var request = server.Requests.Single();
        Assert.Equal(("POST", "/api/items/b1/play"), (request.Method, request.Url.AbsolutePath));
        using var body = JsonDocument.Parse(request.Body!);
        Assert.Equal("DEV1", body.RootElement.GetProperty("deviceInfo").GetProperty("deviceId").GetString());
        Assert.Equal("Ex Libris for Windows", body.RootElement.GetProperty("deviceInfo").GetProperty("clientName").GetString());
        Assert.False(body.RootElement.GetProperty("forceTranscode").GetBoolean());
        Assert.Contains("audio/mpeg", body.RootElement.GetProperty("supportedMimeTypes").EnumerateArray().Select(e => e.GetString()));

        Assert.Equal("ses1", session.Id);
        Assert.Equal(1234.5, session.CurrentTime);
        Assert.Equal(PlayMethod.DirectPlay, session.PlayMethod);
        Assert.Equal(2, session.AudioTracks.Count);
        Assert.Equal(2, session.Chapters.Count);
    }

    [Fact]
    public async Task An_episode_plays_from_its_own_address()
    {
        var (client, server) = await SignedIn(_ => FakeServer.Json(SessionJson));
        await client.StartPlaybackAsync("pod1", "ep1", Device);
        Assert.Equal("/api/items/pod1/play/ep1", server.Requests.Single().Url.AbsolutePath);
    }

    [Fact]
    public async Task Sync_close_and_progress_send_the_right_bodies()
    {
        var (client, server) = await SignedIn(_ => FakeServer.Status(HttpStatusCode.OK));
        await client.SyncSessionAsync("ses1", 100.5, 15, 7200);
        await client.CloseSessionAsync("ses1", 200, 3, 7200);
        await client.CloseSessionWithoutProgressAsync("ses1");
        await client.UpdateProgressAsync("b1", null, 3600, 7200);

        Assert.Equal(("POST", "/api/session/ses1/sync", """{"currentTime":100.5,"timeListened":15,"duration":7200}"""),
            (server.Requests[0].Method, server.Requests[0].Url.AbsolutePath, server.Requests[0].Body));
        Assert.Equal(("/api/session/ses1/close", """{"currentTime":200,"timeListened":3,"duration":7200}"""),
            (server.Requests[1].Url.AbsolutePath, server.Requests[1].Body));
        // No body at all, so the server leaves progress alone.
        Assert.Equal("/api/session/ses1/close", server.Requests[2].Url.AbsolutePath);
        Assert.True(string.IsNullOrEmpty(server.Requests[2].Body));
        Assert.Equal(("PATCH", "/api/me/progress/b1", """{"currentTime":3600,"duration":7200,"progress":0.5}"""),
            (server.Requests[3].Method, server.Requests[3].Url.AbsolutePath, server.Requests[3].Body));
    }

    [Fact]
    public void Streaming_tracks_use_the_public_session_address_in_order()
    {
        var session = JsonSerializer.Deserialize<PlaybackSession>(SessionJson, Json.Options)!;
        var tracks = Timeline.StreamingTracks(session, p => new Uri(new Uri("https://abs.example.com/"), p));

        Assert.Equal(["https://abs.example.com/public/session/ses1/track/1", "https://abs.example.com/public/session/ses1/track/2"],
            tracks.Select(t => t.Url.ToString()));
        Assert.All(tracks, t => Assert.False(t.NeedsAuth));
    }

    [Fact]
    public void A_transcoded_stream_uses_its_own_address_with_the_token()
    {
        var session = JsonSerializer.Deserialize<PlaybackSession>(SessionJson.Replace("\"playMethod\":0", "\"playMethod\":2"), Json.Options)!;
        var tracks = Timeline.StreamingTracks(session, p => new Uri(new Uri("https://abs.example.com/"), p));

        Assert.Equal("https://abs.example.com/api/items/b1/file/1", tracks[0].Url.ToString());
        Assert.All(tracks, t => Assert.True(t.NeedsAuth));
    }
}

public class TimelineTests
{
    private static readonly Uri Somewhere = new("https://abs.example.com/x");
    private static readonly List<PlayableTrack> Tracks =
        [new(0, 100, Somewhere, false), new(100, 50, Somewhere, false), new(150, 80, Somewhere, false)];
    private static readonly List<Chapter> Chapters =
        [new() { Id = 0, Start = 0, End = 60, Title = "A" }, new() { Id = 1, Start = 60, End = 130, Title = "B" },
         new() { Id = 2, Start = 130, End = 230, Title = "C" }];

    [Theory]
    [InlineData(0, 0)]
    [InlineData(99.5, 0)]
    [InlineData(100, 1)]
    [InlineData(149.995, 2)] // within a hundredth of the next file counts as the next file
    [InlineData(229, 2)]
    public void The_file_holding_a_moment(double time, int index) => Assert.Equal(index, Timeline.TrackIndex(Tracks, time));

    [Fact]
    public void Chapters_and_moving_between_them()
    {
        Assert.Equal(1, Timeline.ChapterIndex(Chapters, 59.8)); // a quarter-second early
        Assert.Equal(0, Timeline.ChapterIndex(Chapters, 59.7));
        Assert.Null(Timeline.ChapterIndex([], 10));

        Assert.Equal(130, Timeline.NextChapterStart(Chapters, 70));
        Assert.Null(Timeline.NextChapterStart(Chapters, 140));
        Assert.Equal(60, Timeline.PreviousChapterStart(Chapters, 70)); // 10s in: back to this chapter's start
        Assert.Equal(0, Timeline.PreviousChapterStart(Chapters, 62));  // 2s in: the chapter before
        Assert.Equal(0, Timeline.PreviousChapterStart(Chapters, 1));   // first chapter stays put
    }

    [Fact]
    public void Backing_up_after_a_pause()
    {
        Assert.Equal(0, Timeline.RewindAfterPause(TimeSpan.FromMinutes(59)));
        Assert.Equal(15, Timeline.RewindAfterPause(TimeSpan.FromHours(1)));
        Assert.Equal(60, Timeline.RewindFloor(Chapters, 70)); // doesn't spill into the chapter before
        Assert.Equal(0, Timeline.RewindFloor(Chapters, 63));  // unless right at the start
    }

    [Theory]
    [InlineData(100, 1000, 100)]
    [InlineData(996, 1000, 0)]  // finished: start over
    [InlineData(-3, 1000, 0)]
    public void Where_to_begin(double saved, double duration, double expected) =>
        Assert.Equal(expected, Timeline.StartPosition(saved, duration));

    [Fact]
    public void The_newest_saved_position_wins()
    {
        var server = new MediaProgress { LibraryItemId = "b1", CurrentTime = 500, LastUpdate = 2000 };
        var older = new LocalProgressEntry { ItemId = "b1", CurrentTime = 400, UpdatedAt = 1000 };
        var newer = new LocalProgressEntry { ItemId = "b1", CurrentTime = 600, UpdatedAt = 3000 };

        Assert.Equal(600, Timeline.SavedPosition(server, newer, 550));
        Assert.Equal(550, Timeline.SavedPosition(server, older, 550)); // the new session's own position
        Assert.Equal(500, Timeline.SavedPosition(server, older, null));
        Assert.Equal(0, Timeline.SavedPosition(new MediaProgress { LibraryItemId = "b1", CurrentTime = 500, IsFinished = true }, null, null));
        Assert.Equal(400, Timeline.SavedPosition(null, older, null));
    }
}

public sealed class LocalProgressStoreTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"exlibris-progress-{Guid.NewGuid():N}.json");

    public void Dispose()
    {
        if (File.Exists(_file)) File.Delete(_file);
    }

    [Fact]
    public void Positions_and_unsent_listening_are_kept_between_launches()
    {
        var store = new LocalProgressStore(_file);
        store.Record("b1", null, 100, 1000, pending: true, addListening: 10);
        store.Record("b1", null, 120, 1000, pending: true, addListening: 5);
        store.Record("p1", "e1", 30, 60, pending: false);

        var again = new LocalProgressStore(_file);
        var entry = again.Entry("b1", null)!;
        Assert.Equal(120, entry.CurrentTime);
        Assert.Equal(15, entry.UnsentListening);
        Assert.True(entry.Pending);
        Assert.Equal(30, again.Entry("p1", "e1")!.CurrentTime);
        Assert.True(again.HasPending);

        again.MarkSynced("b1", null, 15);
        Assert.False(again.Entry("b1", null)!.Pending);
        Assert.Equal(0, again.Entry("b1", null)!.UnsentListening);
        Assert.False(again.HasPending);
    }

    [Fact]
    public async Task Sending_skips_what_the_server_has_newer_and_stops_when_away()
    {
        var store = new LocalProgressStore(_file);
        store.Record("old", null, 10, 100, pending: true);
        store.Record("new", null, 20, 100, pending: true);
        store.Record("down", null, 30, 100, pending: true);
        var sent = new List<string>();

        var result = await store.FlushPendingAsync(
            (id, _) => id == "old" ? new MediaProgress { LibraryItemId = id, LastUpdate = double.MaxValue } : null,
            e =>
            {
                if (e.ItemId == "down") throw new HttpRequestException("away");
                sent.Add(e.ItemId);
                return Task.CompletedTask;
            });

        Assert.True(result);
        Assert.Equal(["new"], sent);
        Assert.False(store.Entry("old", null)!.Pending); // the server's newer one stands
        Assert.True(store.Entry("down", null)!.Pending); // tried again next time
    }
}
