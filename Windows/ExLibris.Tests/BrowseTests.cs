using System.Text.Json;

using ExLibris.Core.Api;
using ExLibris.Core.Browse;

namespace ExLibris.Tests;

public class BrowseTests
{
    private static LibraryItem Book(string id, string title, string? author = null, double added = 0, double duration = 0,
                                    string[]? genres = null, string? narrator = null) =>
        JsonSerializer.Deserialize<LibraryItem>(JsonSerializer.Serialize(new
        {
            id, mediaType = "book", addedAt = added,
            media = new { duration, metadata = new { title, authorName = author, genres = genres ?? [], narratorName = narrator } },
        }), Json.Options)!;

    [Fact]
    public void Titles_sort_naturally_and_without_a_leading_article()
    {
        var items = new[] { Book("1", "The Zebra"), Book("2", "Book 10"), Book("3", "An Apple"), Book("4", "book 2"), Book("5", "Middle") };
        Assert.Equal(["An Apple", "book 2", "Book 10", "Middle", "The Zebra"], BookSort.Title.Sorted(items).Select(i => i.Title));
    }

    [Fact]
    public void Other_sorts_follow_the_server()
    {
        var items = new[] { Book("a", "A", "Zed", added: 1, duration: 300), Book("b", "B", "Amy", added: 3, duration: 100), Book("c", "C", null, added: 2, duration: 200) };
        Assert.Equal(["c", "b", "a"], BookSort.Author.Sorted(items).Select(i => i.Id));
        Assert.Equal(["b", "c", "a"], BookSort.Added.Sorted(items).Select(i => i.Id));
        Assert.Equal(["b", "c", "a"], BookSort.Duration.Sorted(items).Select(i => i.Id));
        Assert.True(BookSort.Added.Descending());
        Assert.Equal("media.duration", BookSort.Duration.Key());
        Assert.Equal(BookSort.Author, BookSorts.Parse("author"));
        Assert.Equal(BookSort.Title, BookSorts.Parse("nonsense"));
    }

    [Fact]
    public void Genres_and_narrators_stored_as_one_string_are_split()
    {
        var item = Book("1", "T", genres: ["Action & Adventure, Fantasy", "Romance"], narrator: "Ann Reader, Bob Voice");
        Assert.Equal(["Action & Adventure", "Fantasy", "Romance"], BookFilter.Genres(item));
        Assert.Equal(["Ann Reader", "Bob Voice"], BookFilter.Narrators(item));
        Assert.Equal(["Action & Adventure", "Fantasy", "Mystery", "Romance"],
            BookFilter.Options([item, Book("2", "U", genres: ["Mystery", "fantasy"])], BookFilter.Genres).Where(g => g != "fantasy"));
    }

    [Fact]
    public void Progress_filters_use_this_PCs_progress()
    {
        var progress = new Dictionary<string, MediaProgress>
        {
            ["started"] = new() { LibraryItemId = "started", CurrentTime = 50, Progress = 0.1 },
            ["done"] = new() { LibraryItemId = "done", IsFinished = true, Progress = 1 },
            ["opened"] = new() { LibraryItemId = "opened", CurrentTime = 0 },
        };
        var items = new[] { Book("started", "S"), Book("done", "D"), Book("opened", "O"), Book("new", "N") };
        IEnumerable<string> Matching(ProgressFilter p) =>
            items.Where(i => new BookFilter(p).Matches(i, progress.GetValueOrDefault)).Select(i => i.Id);

        Assert.Equal(["started"], Matching(ProgressFilter.InProgress));
        Assert.Equal(["done"], Matching(ProgressFilter.Finished));
        Assert.Equal(["opened", "new"], Matching(ProgressFilter.NotStarted));
        Assert.Equal(4, Matching(ProgressFilter.Any).Count());
    }

    [Fact]
    public void Genre_and_narrator_filters_combine()
    {
        var a = Book("a", "A", genres: ["Fantasy, Romance"], narrator: "Ann");
        var b = Book("b", "B", genres: ["Fantasy"], narrator: "Bob");
        var filter = new BookFilter(Genre: "Fantasy", Narrator: "Bob");
        Assert.True(filter.IsActive);
        Assert.False(filter.Matches(a, _ => null));
        Assert.True(filter.Matches(b, _ => null));
        Assert.False(new BookFilter().IsActive);
    }
}

public class BrowseRequestTests
{
    private static async Task<(AbsClient Client, FakeServer Server)> SignedIn(Func<HttpResponseMessage> answer)
    {
        var server = new FakeServer(s => s.Url.AbsolutePath == "/login" ? FakeServer.Json(FakeServer.LoginJson()) : answer());
        var t = new TestClient(server);
        await t.Client.LoginAsync("https://abs.example.com", "claire", "pw");
        server.Requests.Clear();
        return (t.Client, server);
    }

    [Fact]
    public async Task A_page_of_books_asks_for_that_page_in_that_order()
    {
        var (client, server) = await SignedIn(() => FakeServer.Json("""{"results":[{"id":"b1","mediaType":"book","media":{"metadata":{"title":"One"}}},{"id":"bad"}],"total":120}"""));
        var page = await client.ItemsAsync("lib1", page: 2, limit: 50, sort: "addedAt", desc: true);

        Assert.Equal(120, page.Total);
        Assert.Equal("b1", Assert.Single(page.Results).Id);
        var url = server.Requests.Single().Url;
        Assert.Equal("/api/libraries/lib1/items", url.AbsolutePath);
        var query = System.Web.HttpUtility.ParseQueryString(url.Query);
        Assert.Equal(("50", "2", "addedAt", "1", "1"), (query["limit"], query["page"], query["sort"], query["desc"], query["minified"]));
        Assert.Equal("Bearer access-1", server.Requests.Single().Authorization);
    }

    [Fact]
    public async Task Search_returns_books_and_podcasts()
    {
        var (client, server) = await SignedIn(() => FakeServer.Json("""
            {"book":[{"libraryItem":{"id":"b1","mediaType":"book","media":{"metadata":{"title":"Court"}}}}],
             "podcast":[],"authors":[{"id":"a1","name":"Someone"}]}
            """));
        var results = await client.SearchAsync("lib1", "court & co");

        Assert.Equal("b1", Assert.Single(results).Id);
        var url = server.Requests.Single().Url;
        Assert.Equal("/api/libraries/lib1/search", url.AbsolutePath);
        Assert.Equal("court & co", System.Web.HttpUtility.ParseQueryString(url.Query)["q"]);
    }
}

public class BrowseModelTests
{
    private static T Read<T>(string json) => System.Text.Json.JsonSerializer.Deserialize<T>(json, Json.Options)!;
    private const string Book = """{"id":"b1","mediaType":"book","media":{"duration":3600,"metadata":{"title":"One","authorName":"Ann"}}}""";

    [Fact]
    public void Series_authors_and_lists_skip_entries_that_do_not_fit()
    {
        var series = Read<SeriesPage>($$"""{"results":[{"id":"s1","name":"Saga","books":[{{Book}},{"id":"x"}]},{"name":"no id"}],"total":2}""");
        Assert.Equal("Saga", Assert.Single(series.Results).Name);
        Assert.Single(series.Results[0].Books);

        var authors = Read<AuthorsResponse>("""{"authors":[{"id":"a1","name":"Ann","numBooks":2,"imagePath":"/x.jpg"},{"id":"a2"}]}""");
        Assert.Equal("Ann", Assert.Single(authors.Authors).Name);

        var playlist = Read<Playlist>("""
            {"id":"p1","name":"Road trip","items":[
              {"libraryItemId":"b1","libraryItem":BOOK},
              {"libraryItemId":"pod1","episodeId":"e1",
               "libraryItem":{"id":"pod1","mediaType":"podcast","media":{"metadata":{"title":"A Podcast"}}},
               "episode":{"id":"e1","title":"Episode One","audioFile":{"duration":600}}},
              {"episodeId":"broken"}]}
            """.Replace("BOOK", Book));
        Assert.Equal(2, playlist.Items.Count);
        Assert.Equal(("One", "Ann"), (playlist.Items[0].Title, playlist.Items[0].Subtitle));
        Assert.Equal(("Episode One", "A Podcast"), (playlist.Items[1].Title, playlist.Items[1].Subtitle));
        Assert.Equal("pod1-e1", playlist.Items[1].Key);

        var collection = Read<BookCollection>($$"""{"id":"c1","name":"Favourites","description":null,"books":[{{Book}},{{Book}}]}""");
        Assert.Equal(7200, collection.TotalDuration);
    }

    [Theory]
    [InlineData(0, "")]
    [InlineData(20, "<1m")]
    [InlineData(45 * 60, "45m")]
    [InlineData(3 * 3600, "3h")]
    [InlineData(12 * 3600 + 5 * 60 + 30, "12h 5m")]
    [InlineData(double.NaN, "")]
    public void Durations_are_short(double seconds, string expected) => Assert.Equal(expected, ExLibris.Core.Text.TextFormat.ShortDuration(seconds));

    [Fact]
    public void Bios_lose_their_html()
    {
        Assert.Equal("First line\nSecond & more\n\nNext para",
            ExLibris.Core.Text.TextFormat.StripHtml("<p>First line<br/>Second &amp; <b>more</b></p><p>Next para</p>"));
        Assert.Equal("AB", ExLibris.Core.Text.TextFormat.Initials("ann  brown carter"));
        Assert.Equal("1 book · 2h", ExLibris.Core.Text.TextFormat.Dot(ExLibris.Core.Text.TextFormat.Count(1, "book"), "", "2h"));
    }
}

public class BrowseListRequestTests
{
    [Fact]
    public async Task A_series_asks_for_its_books_by_base64_id_in_reading_order()
    {
        var server = new FakeServer(s => s.Url.AbsolutePath == "/login"
            ? FakeServer.Json(FakeServer.LoginJson())
            : FakeServer.Json("""{"results":[],"total":0}"""));
        var t = new TestClient(server);
        await t.Client.LoginAsync("https://abs.example.com", "claire", "pw");
        server.Requests.Clear();

        await t.Client.SeriesBooksAsync("lib1", "ser_1/x");

        var query = System.Web.HttpUtility.ParseQueryString(server.Requests.Single().Url.Query);
        Assert.Equal("series." + Convert.ToBase64String("ser_1/x"u8.ToArray()), query["filter"]);
        Assert.Equal("sequence", query["sort"]);
    }

    [Fact]
    public async Task Every_page_of_series_is_fetched()
    {
        var server = new FakeServer(s =>
        {
            if (s.Url.AbsolutePath == "/login") return FakeServer.Json(FakeServer.LoginJson());
            var page = System.Web.HttpUtility.ParseQueryString(s.Url.Query)["page"];
            var name = page == "0" ? "A" : "B";
            return FakeServer.Json($$"""{"results":[{"id":"{{name}}","name":"{{name}}"}],"total":2}""");
        });
        var t = new TestClient(server);
        await t.Client.LoginAsync("https://abs.example.com", "claire", "pw");

        Assert.Equal(["A", "B"], (await t.Client.AllSeriesAsync("lib1")).Select(s => s.Name));
    }
}

public class BookPageTests
{
    private static async Task<(AbsClient Client, FakeServer Server)> SignedIn(Func<FakeServer.Seen, HttpResponseMessage> answer)
    {
        var server = new FakeServer(s => s.Url.AbsolutePath == "/login" ? FakeServer.Json(FakeServer.LoginJson()) : answer(s));
        var t = new TestClient(server);
        await t.Client.LoginAsync("https://abs.example.com", "claire", "pw");
        server.Requests.Clear();
        return (t.Client, server);
    }

    [Theory]
    [InlineData(0, "0:00")]
    [InlineData(65.9, "1:05")]
    [InlineData(3723, "1:02:03")]
    [InlineData(36000, "10:00:00")]
    public void Clock_times(double seconds, string expected) => Assert.Equal(expected, ExLibris.Core.Text.TextFormat.Clock(seconds));

    [Theory]
    [InlineData(0, 8, "0:00 / 8s long")]
    [InlineData(29, 3383, "0:29 / 56m23s long")]
    [InlineData(6264, 632, "1:44:24 / 10m32s long")]
    [InlineData(3600, 3605.7, "1:00:00 / 1h0m5s long")]
    public void Chapter_start_and_length(double start, double length, string expected) =>
        Assert.Equal(expected, ExLibris.Core.Text.TextFormat.StartAndLength(start, length));

    [Fact]
    public async Task A_book_is_fetched_expanded_with_chapters_and_links()
    {
        var (client, server) = await SignedIn(_ => FakeServer.Json("""
            {"id":"b1","libraryId":"lib1","mediaType":"book","media":{"duration":7200,
              "chapters":[{"id":0,"start":0,"end":1800.5,"title":"Opening"},{"id":1,"start":1800.5,"end":7200,"title":"The rest"},{"title":"broken"}],
              "metadata":{"title":"One","authors":[{"id":"a1","name":"Ann"}],"narrators":["Nora","Ned"],
                          "series":[{"id":"s1","name":"Saga","sequence":2}],"genres":["Fantasy"],"publishedYear":2020}}}
            """));
        var item = await client.ItemAsync("b1");

        Assert.Equal("expanded=1", server.Requests.Single().Url.Query.TrimStart('?'));
        Assert.Equal(["Opening", "The rest"], item.Media.Chapters.Select(c => c.Title));
        Assert.Equal(1800.5, item.Media.Chapters[0].Length);
        Assert.Equal("Ann", item.Media.Metadata.Authors.Single().Name);
        Assert.Equal("2", item.Media.Metadata.Series.Single().Sequence);
        Assert.Equal("2020", item.Media.Metadata.PublishedYear);
    }

    [Fact]
    public async Task Marking_finished_patches_the_progress()
    {
        var (client, server) = await SignedIn(_ => FakeServer.Status(System.Net.HttpStatusCode.OK));
        await client.SetFinishedAsync("b1", null, true);
        await client.SetFinishedAsync("pod1", "ep1", false);

        Assert.Equal(("PATCH", "/api/me/progress/b1", """{"isFinished":true}"""),
            (server.Requests[0].Method, server.Requests[0].Url.AbsolutePath, server.Requests[0].Body));
        Assert.Equal("/api/me/progress/pod1/ep1", server.Requests[1].Url.AbsolutePath);
        Assert.Equal("""{"isFinished":false}""", server.Requests[1].Body);
    }
}
