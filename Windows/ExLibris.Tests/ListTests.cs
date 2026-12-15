using System.Net;
using System.Text.Json;
using ExLibris.Core.Api;

namespace ExLibris.Tests;

public sealed class ListTests
{
    private static async Task<(AbsClient Client, FakeServer Server)> SignedIn()
    {
        var server = new FakeServer(s => s.Url.AbsolutePath == "/login" ? FakeServer.Json(FakeServer.LoginJson()) : FakeServer.Status(HttpStatusCode.OK));
        var t = new TestClient(server);
        await t.Client.LoginAsync("https://abs.example.com", "claire", "pw");
        server.Requests.Clear();
        return (t.Client, server);
    }

    private static JsonElement BodyOf(FakeServer.Seen seen) => JsonDocument.Parse(seen.Body!).RootElement;

    private static string Line(FakeServer.Seen seen) => $"{seen.Method} {seen.Url.AbsolutePath}";

    [Fact]
    public async Task Playlist_changes_go_to_the_right_addresses()
    {
        var (client, server) = await SignedIn();
        var book = new PlaylistItemRef("b1");
        var episode = new PlaylistItemRef("p1", "e1");
        await client.CreatePlaylistAsync("lib1", "Road trip", book);
        await client.AddToPlaylistAsync("pl1", episode);
        await client.RemoveFromPlaylistAsync("pl1", book);
        await client.RemoveFromPlaylistAsync("pl1", episode);
        await client.RenamePlaylistAsync("pl1", "Long drive");
        await client.ReorderPlaylistAsync("pl1", [episode, book]);
        await client.DeletePlaylistAsync("pl1");
        Assert.Equal(
            ["POST /api/playlists", "POST /api/playlists/pl1/item", "DELETE /api/playlists/pl1/item/b1",
             "DELETE /api/playlists/pl1/item/p1/e1", "PATCH /api/playlists/pl1", "PATCH /api/playlists/pl1",
             "DELETE /api/playlists/pl1"],
            server.Requests.Select(Line));

        var created = BodyOf(server.Requests[0]);
        Assert.Equal(("lib1", "Road trip"), (created.GetProperty("libraryId").GetString(), created.GetProperty("name").GetString()));
        var first = created.GetProperty("items").EnumerateArray().Single();
        Assert.Equal("b1", first.GetProperty("libraryItemId").GetString());
        Assert.False(first.TryGetProperty("episodeId", out _));

        var added = BodyOf(server.Requests[1]);
        Assert.Equal(("p1", "e1"), (added.GetProperty("libraryItemId").GetString(), added.GetProperty("episodeId").GetString()));
        Assert.Equal("Long drive", BodyOf(server.Requests[4]).GetProperty("name").GetString());
        Assert.Equal(["p1", "b1"], BodyOf(server.Requests[5]).GetProperty("items").EnumerateArray()
            .Select(i => i.GetProperty("libraryItemId").GetString()));
    }

    [Fact]
    public async Task Collection_changes_go_to_the_right_addresses()
    {
        var (client, server) = await SignedIn();
        await client.CreateCollectionAsync("lib1", "Favourites", "b1");
        await client.AddToCollectionAsync("c1", "b2");
        await client.RemoveFromCollectionAsync("c1", "b1");
        await client.UpdateCollectionAsync("c1", "Best", "Books to reread");
        await client.ReorderCollectionAsync("c1", ["b2", "b1"]);
        await client.DeleteCollectionAsync("c1");
        Assert.Equal(
            ["POST /api/collections", "POST /api/collections/c1/book", "DELETE /api/collections/c1/book/b1",
             "PATCH /api/collections/c1", "PATCH /api/collections/c1", "DELETE /api/collections/c1"],
            server.Requests.Select(Line));
        Assert.Equal(["b1"], BodyOf(server.Requests[0]).GetProperty("books").EnumerateArray().Select(b => b.GetString()));
        Assert.Equal("b2", BodyOf(server.Requests[1]).GetProperty("id").GetString());
        var details = BodyOf(server.Requests[3]);
        Assert.Equal(("Best", "Books to reread"), (details.GetProperty("name").GetString(), details.GetProperty("description").GetString()));
        Assert.Equal(["b2", "b1"], BodyOf(server.Requests[4]).GetProperty("books").EnumerateArray().Select(b => b.GetString()));
    }

    [Fact]
    public void Lists_know_what_they_hold()
    {
        var playlist = JsonSerializer.Deserialize<Playlist>("""
            {"id":"pl1","name":"Mix","items":[{"libraryItemId":"b1"},{"libraryItemId":"p1","episodeId":"e1"}]}
            """, Json.Options)!;
        Assert.True(playlist.Contains(new("b1")));
        Assert.True(playlist.Contains(new("p1", "e1")));
        Assert.False(playlist.Contains(new("p1")));
        Assert.False(playlist.Contains(new("p1", "e2")));

        var collection = JsonSerializer.Deserialize<BookCollection>("""
            {"id":"c1","name":"Favourites","books":[{"id":"b1","mediaType":"book","media":{"metadata":{"title":"One"}}}]}
            """, Json.Options)!;
        Assert.True(collection.Contains("b1"));
        Assert.False(collection.Contains("b2"));
    }
}
