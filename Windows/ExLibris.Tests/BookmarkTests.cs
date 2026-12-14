using System.Net;
using System.Text.Json;
using ExLibris.Core.Api;
using ExLibris.Core.Playback;

namespace ExLibris.Tests;

public sealed class BookmarkTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"exlibris-bookmarks-{Guid.NewGuid():N}.json");

    public void Dispose()
    {
        if (File.Exists(_file)) File.Delete(_file);
    }

    private static Bookmark B(string item, double time, string title = "") => new() { LibraryItemId = item, Time = time, Title = title };

    private static async Task<(AbsClient Client, FakeServer Server)> SignedIn(Func<FakeServer.Seen, HttpResponseMessage> answer)
    {
        var server = new FakeServer(s => s.Url.AbsolutePath == "/login" ? FakeServer.Json(FakeServer.LoginJson()) : answer(s));
        var t = new TestClient(server);
        await t.Client.LoginAsync("https://abs.example.com", "claire", "pw");
        server.Requests.Clear();
        return (t.Client, server);
    }

    [Fact]
    public void The_account_brings_its_bookmarks_skipping_broken_ones()
    {
        var user = JsonSerializer.Deserialize<User>("""
            {"id":"u1","username":"claire","bookmarks":[
              {"libraryItemId":"b1","title":"Chapter 3","time":125,"createdAt":1700000000000},
              {"libraryItemId":"b1","time":12.5},
              {"title":"no book or time"}]}
            """, Json.Options)!;
        Assert.Equal(2, user.Bookmarks!.Count);
        Assert.Equal(("Chapter 3", 125.0), (user.Bookmarks[0].Title, user.Bookmarks[0].Time));
        Assert.Equal("", user.Bookmarks[1].Title);
        Assert.Equal("Bookmark", user.Bookmarks[1].DisplayTitle);

        var without = JsonSerializer.Deserialize<User>("""{"id":"u1","username":"claire"}""", Json.Options)!;
        Assert.Null(without.Bookmarks); // not sent: keep what we have
    }

    [Fact]
    public void Times_go_in_addresses_without_a_trailing_point_zero()
    {
        Assert.Equal("125", B("b1", 125).TimeParameter);
        Assert.Equal("12.5", B("b1", 12.5).TimeParameter);
        Assert.Equal("0", B("b1", 0).TimeParameter);
    }

    [Fact]
    public void Adding_takes_the_whole_second_and_keeps_one_per_second()
    {
        var store = new BookmarkStore(_file);
        var changes = 0;
        store.Changed += () => changes++;

        var first = store.Add("b1", 125.9, " Chapter 3 ");
        var again = store.Add("b1", 125.2, "Something else");

        Assert.Equal(125, first.Time);
        Assert.Equal("Chapter 3", first.Title);
        Assert.Equal((first.Id, "Chapter 3"), (again.Id, again.Title)); // the one already there
        Assert.Single(store.All);
        Assert.Equal(1, store.PendingCount);
        Assert.Equal(1, changes);
        Assert.NotNull(first.CreatedAt);
    }

    [Fact]
    public void Changes_lay_over_the_servers_bookmarks_and_survive_a_restart()
    {
        var store = new BookmarkStore(_file);
        store.ApplyServer([B("b1", 300, "Later"), B("b1", 60, "Early"), B("b2", 10, "Other book")]);
        var early = store.ForItem("b1")[0];
        Assert.Equal(["Early", "Later"], store.ForItem("b1").Select(b => b.Title));

        store.Rename(early, "The beginning");
        store.Delete(store.ForItem("b2")[0]);
        store.Add("b1", 200, "Middle");
        Assert.False(store.Rename(store.ForItem("b1")[0], "  ")); // a blank name changes nothing

        // The server's next answer doesn't have the changes yet; they still show.
        store.ApplyServer([B("b1", 300, "Later"), B("b1", 60, "Early"), B("b2", 10, "Other book")]);
        var reopened = new BookmarkStore(_file);
        foreach (var s in new[] { store, reopened })
        {
            Assert.Equal(["The beginning", "Middle", "Later"], s.ForItem("b1").Select(b => b.Title));
            Assert.Empty(s.ForItem("b2"));
            Assert.Equal(3, s.PendingCount);
        }
    }

    [Fact]
    public async Task Flushing_sends_each_change_in_order_to_the_right_address()
    {
        var (client, server) = await SignedIn(_ => FakeServer.Json("{}"));
        var store = new BookmarkStore(_file);
        store.ApplyServer([B("b1", 12.5, "Old")]);
        store.Add("b1", 125.7, "Chapter 3");
        store.Rename(store.ForItem("b1")[0], "Renamed");
        store.Delete(store.ForItem("b1")[0]);

        Assert.True(await store.FlushAsync(c => client.SendBookmarkChangeAsync(c)));

        Assert.Equal(
            [("POST", "/api/me/item/b1/bookmark"), ("PATCH", "/api/me/item/b1/bookmark"), ("DELETE", "/api/me/item/b1/bookmark/12.5")],
            server.Requests.Select(r => (r.Method, r.Url.AbsolutePath)));
        using (var body = JsonDocument.Parse(server.Requests[0].Body!))
        {
            Assert.Equal(125, body.RootElement.GetProperty("time").GetDouble());
            Assert.Equal("Chapter 3", body.RootElement.GetProperty("title").GetString());
        }
        using (var body = JsonDocument.Parse(server.Requests[1].Body!))
        {
            Assert.Equal(12.5, body.RootElement.GetProperty("time").GetDouble());
            Assert.Equal("Renamed", body.RootElement.GetProperty("title").GetString());
        }
        Assert.Equal(0, store.PendingCount);
        Assert.Equal(["Chapter 3"], store.ForItem("b1").Select(b => b.Title));
        Assert.Equal(0, new BookmarkStore(_file).PendingCount);
    }

    [Fact]
    public async Task Away_from_the_server_changes_wait_and_refused_ones_are_dropped()
    {
        var away = true;
        var (client, server) = await SignedIn(s =>
            away ? throw new HttpRequestException(HttpRequestError.ConnectionError, "away")
            : s.Method == "DELETE" ? FakeServer.Status(HttpStatusCode.NotFound, "Bookmark not found")
            : FakeServer.Json("{}"));
        var store = new BookmarkStore(_file);
        store.ApplyServer([B("b1", 60, "Gone elsewhere")]);
        store.Delete(store.ForItem("b1")[0]);
        store.Add("b1", 90, "New");

        Assert.False(await store.FlushAsync(c => client.SendBookmarkChangeAsync(c)));
        Assert.Equal(2, store.PendingCount);
        Assert.Equal(["New"], store.ForItem("b1").Select(b => b.Title));

        away = false;
        server.Requests.Clear();
        Assert.True(await store.FlushAsync(c => client.SendBookmarkChangeAsync(c)));
        Assert.Equal(["DELETE", "POST"], server.Requests.Select(r => r.Method));
        Assert.Equal(0, store.PendingCount);
    }

    [Fact]
    public async Task Signing_out_while_sending_forgets_everything()
    {
        var store = new BookmarkStore(_file);
        store.Add("b1", 90, "New");
        store.Add("b1", 120, "Another");
        var sent = 0;
        Assert.True(await store.FlushAsync(_ =>
        {
            sent++;
            store.Reset(); // signed out mid-request
            return Task.CompletedTask;
        }));
        Assert.Equal(1, sent);
        Assert.Empty(store.All);
        Assert.Equal(0, new BookmarkStore(_file).PendingCount);
    }
}
