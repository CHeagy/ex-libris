using System.Net;
using System.Text.Json;
using ExLibris.Core.Api;
using ExLibris.Core.Downloads;

namespace ExLibris.Tests;

public sealed class DownloadTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"exlibris-downloads-{Guid.NewGuid():N}");

    public DownloadTests() => DownloadManager.RetryDelay = TimeSpan.FromMilliseconds(10);

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    private static readonly byte[] One = [1, 2, 3, 4, 5];
    private static readonly byte[] Two = [6, 7, 8];

    private static LibraryItem Book() => JsonSerializer.Deserialize<LibraryItem>("""
        {"id":"b1","mediaType":"book","media":{"duration":200,
          "metadata":{"title":"One","authorName":"Ann","series":[{"id":"s1","name":"Saga","sequence":"2"}]},
          "chapters":[{"id":0,"start":0,"end":200,"title":"All"}],
          "tracks":[{"index":2,"startOffset":120,"duration":80,"contentUrl":"/api/items/b1/file/22","metadata":{"ext":".m4b"}},
                    {"index":1,"startOffset":0,"duration":120,"contentUrl":"/api/items/b1/file/11","mimeType":"audio/mpeg"}]}}
        """, Json.Options)!;

    private static async Task<(AbsClient Client, FakeServer Server)> SignedIn(Func<FakeServer.Seen, HttpResponseMessage> answer)
    {
        var server = new FakeServer(s => s.Url.AbsolutePath == "/login" ? FakeServer.Json(FakeServer.LoginJson()) : answer(s));
        var t = new TestClient(server);
        await t.Client.LoginAsync("https://abs.example.com", "claire", "pw");
        server.Requests.Clear();
        return (t.Client, server);
    }

    private static HttpResponseMessage Bytes(byte[] data) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(data) };

    /// <summary>Waits (briefly) for the background transfer to reach a state.</summary>
    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 200 && !done(); i++) await Task.Delay(25);
        Assert.True(done(), "timed out");
    }

    private DownloadManager Manager(AbsClient client)
    {
        var gate = new object();
        // Runs posted work at once, one at a time, as the UI thread would.
        return new DownloadManager(client, _folder, action => { lock (gate) action(); });
    }

    [Fact]
    public async Task A_download_waits_while_transfers_are_held_and_starts_when_allowed()
    {
        var (client, server) = await SignedIn(s => Bytes(s.Url.AbsolutePath.EndsWith("/11") ? One : Two));
        var manager = Manager(client);
        var allowed = false;
        manager.MayTransfer = () => allowed;
        manager.Download(Book());

        Assert.True(manager.IsWaiting("b1"));
        Assert.Empty(server.Requests);

        allowed = true;
        manager.ResumeIncomplete();
        await Until(() => manager.IsDownloaded("b1"));
        Assert.False(manager.IsWaiting("b1"));
    }

    [Fact]
    public async Task A_book_downloads_every_file_in_order_and_is_remembered()
    {
        var (client, server) = await SignedIn(s => Bytes(s.Url.AbsolutePath.EndsWith("/11") ? One : Two));
        var manager = Manager(client);
        manager.Download(Book());

        await Until(() => manager.IsDownloaded("b1"));
        var record = manager.Record("b1")!;
        Assert.Equal(["track-1.mp3", "track-2.m4b"], record.Tracks.Select(t => t.FileName));
        Assert.Equal(One, File.ReadAllBytes(manager.LocalFile(record, record.Tracks[0])));
        Assert.Equal(Two, File.ReadAllBytes(manager.LocalFile(record, record.Tracks[1])));
        Assert.Equal(8, record.Bytes);
        Assert.Equal(["/api/items/b1/file/11", "/api/items/b1/file/22"], server.Requests.Select(r => r.Url.AbsolutePath));
        Assert.All(server.Requests, r => Assert.Equal("Bearer access-1", r.Authorization));
        Assert.Null(manager.Progress("b1"));

        var again = new DownloadManager(client, _folder, a => a());
        var saved = again.Record("b1")!;
        Assert.True(saved.IsComplete);
        Assert.Equal(("One", "Ann", "Saga"), (saved.Title, saved.Author, saved.Series.Single().Name));
        Assert.Single(saved.Chapters);
        Assert.Single(again.Completed);
    }

    [Fact]
    public async Task A_file_that_keeps_failing_marks_the_download_failed_and_retry_finishes_it()
    {
        var broken = true;
        var (client, server) = await SignedIn(s => broken && s.Url.AbsolutePath.EndsWith("/22")
            ? FakeServer.Status(HttpStatusCode.InternalServerError)
            : Bytes(One));
        var manager = Manager(client);
        manager.Download(Book());

        await Until(() => manager.Record("b1")?.State == DownloadState.Failed);
        Assert.Equal(3, server.Requests.Count(r => r.Url.AbsolutePath.EndsWith("/22")));
        Assert.NotNull(manager.Record("b1")!.ErrorMessage);
        Assert.True(manager.Record("b1")!.Tracks[0].Done);

        broken = false;
        server.Requests.Clear();
        manager.Retry("b1");
        await Until(() => manager.IsDownloaded("b1"));
        Assert.Equal(["/api/items/b1/file/22"], server.Requests.Select(r => r.Url.AbsolutePath)); // the first file isn't fetched again
    }

    [Fact]
    public async Task Removing_deletes_the_files_and_the_record()
    {
        var (client, _) = await SignedIn(_ => Bytes(One));
        var manager = Manager(client);
        manager.Download(Book());
        await Until(() => manager.IsDownloaded("b1"));
        manager.KeepCover("b1", [9, 9]);
        Assert.True(File.Exists(manager.CoverFile("b1")));

        await manager.CancelOrRemoveAsync("b1");
        Assert.Null(manager.Record("b1"));
        Assert.False(Directory.Exists(manager.FolderFor("b1")));
        Assert.False(File.Exists(manager.CoverFile("b1")));
        Assert.Empty(new DownloadManager(client, _folder, a => a()).All);
    }

    [Fact]
    public async Task A_book_without_audio_files_cant_be_downloaded()
    {
        var (client, _) = await SignedIn(_ => Bytes(One));
        var item = JsonSerializer.Deserialize<LibraryItem>("""{"id":"e1","mediaType":"book","media":{"metadata":{"title":"Ebook"}}}""", Json.Options)!;
        Assert.Throws<InvalidOperationException>(() => Manager(client).Download(item));
    }

    [Fact]
    public async Task A_cut_off_transfer_is_not_kept()
    {
        var (client, _) = await SignedIn(_ =>
        {
            var r = Bytes(One);
            r.Content.Headers.ContentLength = 50; // says 50 bytes, sends 5
            return r;
        });
        var file = Path.Combine(_folder, "x.mp3");
        await Assert.ThrowsAnyAsync<Exception>(() => client.DownloadFileAsync("/api/items/b1/file/11", file));
        Assert.False(File.Exists(file));
    }

    [Theory]
    [InlineData("li_123-abc", "li_123-abc")]
    [InlineData("..\\evil/../x", "___evil____x")]
    [InlineData("", "_")]
    public void Names_from_the_server_stay_inside_the_folder(string value, string expected) =>
        Assert.Equal(expected, DownloadManager.SafeName(value));

    [Fact]
    public async Task Saved_ebooks_are_fetched_once_and_listed()
    {
        var (client, server) = await SignedIn(_ => Bytes(One));
        var ebooks = new EbookFiles(client, Path.Combine(_folder, "Ebooks"));
        var item = JsonSerializer.Deserialize<LibraryItem>("""
            {"id":"e1","mediaType":"book","media":{"ebookFile":{"ino":"77","ebookFormat":"epub"},"metadata":{"title":"Ebook","authorName":"Ann"}}}
            """, Json.Options)!;

        var file = await ebooks.FileAsync(item);
        await ebooks.FileAsync(item);

        Assert.Equal("/api/items/e1/ebook", server.Requests.Single().Url.AbsolutePath);
        Assert.EndsWith("e1-77.epub", file);
        Assert.True(ebooks.IsSaved("e1"));
        Assert.Equal(file, ebooks.SavedFile("e1"));
        Assert.Equal(("Ebook", "epub", 5L), (ebooks.Saved.Single().Title, ebooks.Saved.Single().Format, ebooks.Saved.Single().Bytes));

        ebooks.Remove("e1");
        Assert.False(File.Exists(file));
        Assert.Empty(ebooks.Saved);
    }
}
