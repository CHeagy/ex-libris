using System.Net;
using System.Net.Http;
using ExLibris.Core.Api;
using ExLibris.Core.Downloads;

namespace ExLibris.Tests;

public class EbookPositionTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "exlibris-ebook-tests-" + Guid.NewGuid().ToString("N"));
    private string File => Path.Combine(_folder, "ebook-positions.json");
    private string Locations => Path.Combine(_folder, "epub-locations");

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    private static MediaProgress Server(string? location, double lastUpdate, double progress = 0.5) =>
        new() { LibraryItemId = "b1", EbookLocation = location, EbookProgress = progress, LastUpdate = lastUpdate };

    [Fact]
    public void Opens_at_the_servers_place_when_this_PC_has_none()
    {
        var positions = new EbookPositions(File, Locations);
        Assert.Equal(("epubcfi(/6/4)", 0.5), positions.StartPosition(Server("epubcfi(/6/4)", 1000), "b1"));
        Assert.Null(positions.StartPosition(null, "b1"));
    }

    [Fact]
    public void A_place_read_here_later_wins_and_one_read_elsewhere_later_wins()
    {
        var positions = new EbookPositions(File, Locations);
        positions.Save("b1", "epubcfi(/6/8)", 0.3, Server("epubcfi(/6/4)", 1000));
        var savedAt = positions.Position("b1")!.UpdatedAt;

        // The server still has the place it had when this one was saved: nobody read on elsewhere,
        // even though listening to the audio made its timestamp newer.
        Assert.Equal("epubcfi(/6/8)", positions.StartPosition(Server("epubcfi(/6/4)", savedAt + 60_000), "b1")?.Location);
        // Read on another device since: the server's place wins.
        Assert.Equal("epubcfi(/6/20)", positions.StartPosition(Server("epubcfi(/6/20)", savedAt + 60_000), "b1")?.Location);
        // A different place, but older than this PC's: this PC's wins.
        Assert.Equal("epubcfi(/6/8)", positions.StartPosition(Server("epubcfi(/6/20)", savedAt - 60_000), "b1")?.Location);
    }

    [Fact]
    public void Places_are_kept_on_disk_and_progress_stays_between_0_and_1()
    {
        new EbookPositions(File, Locations).Save("b1", "12", 1.4, null);
        var again = new EbookPositions(File, Locations).Position("b1")!;
        Assert.Equal(("12", 1.0, true), (again.Location, again.Progress, again.Pending));
    }

    [Fact]
    public async Task Sending_clears_pending_skips_places_read_on_since_and_stops_when_offline()
    {
        var positions = new EbookPositions(File, Locations);
        positions.Save("b1", "epubcfi(/6/8)", 0.3, null);
        positions.Save("b2", "4", 0.2, null);
        positions.Save("b3", "epubcfi(/6/2)", 0.1, null);
        var later = positions.Position("b1")!.UpdatedAt + 60_000;
        var sent = new List<string>();

        // b2 was read on another device since: not sent. b3 can't be sent (offline): kept for later.
        var any = await positions.FlushPendingAsync(
            id => id == "b2" ? new MediaProgress { LibraryItemId = "b2", EbookLocation = "9", LastUpdate = later } : null,
            (id, p) =>
            {
                if (id == "b3") throw new HttpRequestException("no route", new System.Net.Sockets.SocketException(10051));
                sent.Add($"{id}={p.Location}");
                return Task.CompletedTask;
            });

        Assert.True(any);
        Assert.Equal(["b1=epubcfi(/6/8)"], sent);
        Assert.False(positions.Position("b1")!.Pending);
        Assert.False(positions.Position("b2")!.Pending);
        Assert.True(positions.Position("b3")!.Pending);
    }

    [Fact]
    public async Task A_place_the_server_refuses_is_dropped()
    {
        var positions = new EbookPositions(File, Locations);
        positions.Save("gone", "3", 0.1, null);
        await positions.FlushPendingAsync(_ => null, (_, _) => throw ApiException.Http(404, "Not found"));
        Assert.False(positions.HasPending);
    }

    [Fact]
    public void Page_maps_are_kept_and_cleared_on_sign_out()
    {
        var positions = new EbookPositions(File, Locations);
        positions.SaveLocations("b/1", "[\"epubcfi(/6/2)\"]");
        positions.Save("b1", "2", 0.1, null);
        Assert.Equal("[\"epubcfi(/6/2)\"]", positions.Locations("b/1"));

        positions.RemoveAll();
        Assert.Null(positions.Locations("b/1"));
        Assert.Null(new EbookPositions(File, Locations).Position("b1"));
    }
}

public class EbookProgressRequestTests
{
    [Fact]
    public async Task Your_place_is_sent_as_the_web_reader_sends_it()
    {
        var server = new FakeServer(s => s.Url.AbsolutePath == "/login" ? FakeServer.Json(FakeServer.LoginJson()) : FakeServer.Status(HttpStatusCode.OK));
        var t = new TestClient(server);
        await t.Client.LoginAsync("https://abs.example.com", "claire", "pw");
        server.Requests.Clear();

        await t.Client.UpdateEbookProgressAsync("b1", "epubcfi(/6/4!/4/2/1:0)", 1.2);

        Assert.Equal(("PATCH", "/api/me/progress/b1", """{"ebookLocation":"epubcfi(/6/4!/4/2/1:0)","ebookProgress":1}"""),
            (server.Requests[0].Method, server.Requests[0].Url.AbsolutePath, server.Requests[0].Body));
    }
}
