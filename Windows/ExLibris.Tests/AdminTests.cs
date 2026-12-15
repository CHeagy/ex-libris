using System.Net;
using System.Text.Json;
using ExLibris.Core.Api;

namespace ExLibris.Tests;

public sealed class AdminTests
{
    private static async Task<(AbsClient Client, FakeServer Server)> SignedIn(Func<FakeServer.Seen, HttpResponseMessage> answer)
    {
        var server = new FakeServer(s => s.Url.AbsolutePath == "/login" ? FakeServer.Json(FakeServer.LoginJson()) : answer(s));
        var t = new TestClient(server);
        await t.Client.LoginAsync("https://abs.example.com", "claire", "pw");
        server.Requests.Clear();
        return (t.Client, server);
    }

    private static Dictionary<string, JsonElement> BodyOf(FakeServer.Seen seen) =>
        JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(seen.Body!)!;

    [Fact]
    public async Task Users_are_read_skipping_broken_entries()
    {
        var (client, _) = await SignedIn(_ => FakeServer.Json("""
            {"users":[
              {"id":"u1","username":"claire","type":"root","isActive":true,"lastSeen":1700000000000,
               "permissions":{"download":true,"update":true,"delete":true,"upload":true,"accessExplicitContent":true}},
              {"id":"u2","username":"guest","type":"guest","isActive":false},
              {"username":"no id"}]}
            """));
        var users = await client.UsersAsync();
        Assert.Equal(["claire", "guest"], users.Select(u => u.Username));
        Assert.True(users[0].IsRoot);
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1700000000000), users[0].LastSeenDate);
        Assert.False(users[1].IsActive);
        Assert.Null(users[1].Permissions);
        Assert.Equal("Guest", AdminUser.TypeLabel(users[1].Type));
    }

    [Fact]
    public async Task Creating_a_user_sends_its_details_and_permissions()
    {
        var (client, server) = await SignedIn(_ => FakeServer.Json("""{"user":{"id":"u3","username":"sam"}}"""));
        await client.CreateUserAsync("sam", "secret", "user", new() { ["download"] = true, ["update"] = false });
        var seen = Assert.Single(server.Requests);
        Assert.Equal(("POST", "/api/users"), (seen.Method, seen.Url.AbsolutePath));
        var body = BodyOf(seen);
        Assert.Equal("sam", body["username"].GetString());
        Assert.Equal("secret", body["password"].GetString());
        Assert.Equal("user", body["type"].GetString());
        Assert.True(body["isActive"].GetBoolean());
        Assert.False(body["permissions"].GetProperty("update").GetBoolean());
    }

    [Fact]
    public async Task Editing_a_user_sends_only_what_changed()
    {
        var (client, server) = await SignedIn(_ => FakeServer.Json("""{"user":{"id":"u2","username":"sam"}}"""));
        await client.UpdateUserAsync("u2", new UserChanges { IsActive = false });
        await client.UpdateUserAsync("u2", new UserChanges { Password = "new", Permissions = new() { ["delete"] = true } });
        Assert.Equal(("PATCH", "/api/users/u2"), (server.Requests[0].Method, server.Requests[0].Url.AbsolutePath));
        Assert.Equal(["isActive"], BodyOf(server.Requests[0]).Keys);
        Assert.Equal(["password", "permissions"], BodyOf(server.Requests[1]).Keys.Order());
    }

    [Fact]
    public async Task Sessions_are_asked_for_newest_first_by_page_and_user()
    {
        var (client, server) = await SignedIn(_ => FakeServer.Json("""
            {"total":3,"numPages":2,"page":1,"itemsPerPage":2,"sessions":[
              {"id":"s1","user":{"id":"u1","username":"claire"},"displayTitle":"Dune","timeListening":600,
               "startTime":10,"currentTime":610,"updatedAt":1700000000000,
               "deviceInfo":{"clientName":"Ex Libris","manufacturer":"Dell","model":"XPS 13"}},
              {"id":"s2","deviceInfo":{"clientName":"Abs Web","browserName":"Firefox","osName":"Windows"}},
              {"displayTitle":"no id"}]}
            """));
        var page = await client.ListeningSessionsAsync(1, userId: "u1", perPage: 2);
        var query = server.Requests.Single().Url.Query;
        Assert.Equal("/api/sessions", server.Requests.Single().Url.AbsolutePath);
        foreach (var part in new[] { "page=1", "itemsPerPage=2", "sort=updatedAt", "desc=1", "user=u1" }) Assert.Contains(part, query);
        Assert.Equal((3, 2), (page.Total, page.NumPages));
        Assert.Equal(["s1", "s2"], page.Sessions.Select(s => s.Id));
        Assert.Equal("Ex Libris · Dell XPS 13", page.Sessions[0].DeviceDescription);
        Assert.Equal("Abs Web · Firefox on Windows", page.Sessions[1].DeviceDescription);
    }

    [Fact]
    public async Task Sessions_are_deleted_together()
    {
        var (client, server) = await SignedIn(_ => FakeServer.Status(HttpStatusCode.OK));
        await client.DeleteSessionsAsync(["s1", "s2"]);
        var seen = Assert.Single(server.Requests);
        Assert.Equal(("POST", "/api/sessions/batch/delete"), (seen.Method, seen.Url.AbsolutePath));
        Assert.Equal(["s1", "s2"], BodyOf(seen)["sessions"].EnumerateArray().Select(e => e.GetString()));
    }

    [Fact]
    public async Task Scans_backups_and_deletions_go_to_the_right_addresses()
    {
        var (client, server) = await SignedIn(s => s.Url.AbsolutePath == "/api/backups" && s.Method == "GET"
            ? FakeServer.Json("""{"backups":[{"id":"b1","filename":"2026-12-01.audiobookshelf","fileSize":5242880,"createdAt":1700000000000,"serverVersion":"2.38.0"},{"filename":"no id"}]}""")
            : FakeServer.Status(HttpStatusCode.OK));
        await client.ScanLibraryAsync("lib1");
        await client.ScanLibraryAsync("lib1", force: true);
        var backups = await client.BackupsAsync();
        await client.CreateBackupAsync();
        await client.DeleteBackupAsync("b1");
        await client.DeleteUserAsync("u2");
        Assert.Equal(
            ["POST /api/libraries/lib1/scan", "POST /api/libraries/lib1/scan?force=1", "GET /api/backups",
             "POST /api/backups", "DELETE /api/backups/b1", "DELETE /api/users/u2"],
            server.Requests.Select(r => $"{r.Method} {r.Url.PathAndQuery}"));
        Assert.Equal(("b1", 5242880L, "2.38.0"), (backups.Single().Id, backups[0].FileSize!.Value, backups[0].ServerVersion));
    }
}

public sealed class RelativeTimeTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(0.2, "just now")]
    [InlineData(5, "5 min ago")]
    [InlineData(150, "2 hr ago")]
    [InlineData(1500, "yesterday")]
    [InlineData(4 * 1440, "4 days ago")]
    [InlineData(40 * 1440, "1 month ago")]
    [InlineData(100 * 1440, "3 months ago")]
    [InlineData(400 * 1440, "1 year ago")]
    [InlineData(1000 * 1440, "2 years ago")]
    public void Times_read_as_how_long_ago(double minutes, string expected) =>
        Assert.Equal(expected, ExLibris.Core.Text.TextFormat.Relative(Now.AddMinutes(-minutes), Now));

    [Fact]
    public void No_date_reads_as_never() => Assert.Equal("never", ExLibris.Core.Text.TextFormat.Relative(null, Now));
}
