using System.Net;
using System.Text.Json;
using ExLibris.Core.Api;

namespace ExLibris.Tests;

public sealed class EditTests
{
    private static LibraryItem Book(string json) => JsonSerializer.Deserialize<LibraryItem>(json, Json.Options)!;

    private const string SampleBook = """
        {"id":"b1","mediaType":"book","media":{"tags":["Fave"],"metadata":{
          "title":"Dune","subtitle":"","authors":[{"id":"a1","name":"Frank Herbert"}],"narrators":["Scott Brick","Simon Vance"],
          "series":[{"id":"s1","name":"Dune","sequence":"1"}],"genres":["Science Fiction"],"publishedYear":1965,
          "publisher":"Ace","description":"<p>Spice.</p>","isbn":null,"asin":"B000","language":"English","explicit":false,"abridged":true}}}
        """;

    [Fact]
    public void Edit_starts_from_the_book()
    {
        var edit = BookEdit.From(Book(SampleBook));
        Assert.Equal("Dune", edit.Title);
        Assert.Equal(["Frank Herbert"], edit.Authors);
        Assert.Equal(["Scott Brick", "Simon Vance"], edit.Narrators);
        Assert.Equal([new BookEdit.SeriesEntry("Dune", "1")], edit.Series);
        Assert.Equal(["Fave"], edit.Tags);
        Assert.Equal("1965", edit.PublishedYear);
        Assert.Equal("", edit.Isbn);
        Assert.True(edit.Abridged);
    }

    [Fact]
    public void Edit_falls_back_to_the_name_lines()
    {
        var edit = BookEdit.From(Book("""
            {"id":"b1","mediaType":"book","media":{"metadata":{"title":"T","authorName":"A One, A Two","narratorName":"N"}}}
            """));
        Assert.Equal(["A One", "A Two"], edit.Authors);
        Assert.Equal(["N"], edit.Narrators);
    }

    [Fact]
    public void Split_trims_and_drops_blanks_and_repeats()
    {
        Assert.Equal(["Fantasy", "Romance"], BookEdit.Split(" Fantasy, ,Romance, fantasy,"));
        Assert.Empty(BookEdit.Split(null));
    }

    [Fact]
    public void Save_body_clears_empty_fields_and_names_authors()
    {
        var edit = BookEdit.From(Book(SampleBook));
        edit.Subtitle = "  ";
        edit.Authors = ["Frank Herbert", " ", "Brian Herbert"];
        edit.Series = [new("Dune", " "), new("", "2"), new("Dune Chronicles", "1")];
        edit.Genres = [" Sci-Fi "];
        var body = JsonDocument.Parse(edit.ToBody().ToJsonString()).RootElement;

        Assert.Equal(["Fave"], body.GetProperty("tags").EnumerateArray().Select(t => t.GetString()));
        var meta = body.GetProperty("metadata");
        Assert.Equal("Dune", meta.GetProperty("title").GetString());
        Assert.Equal(JsonValueKind.Null, meta.GetProperty("subtitle").ValueKind);
        Assert.Equal(JsonValueKind.Null, meta.GetProperty("isbn").ValueKind);
        Assert.Equal("1965", meta.GetProperty("publishedYear").GetString());
        Assert.Equal(["Frank Herbert", "Brian Herbert"],
            meta.GetProperty("authors").EnumerateArray().Select(a => a.GetProperty("name").GetString()));
        var series = meta.GetProperty("series").EnumerateArray().ToList();
        Assert.Equal(2, series.Count);
        Assert.Equal(JsonValueKind.Null, series[0].GetProperty("sequence").ValueKind);
        Assert.Equal("1", series[1].GetProperty("sequence").GetString());
        Assert.Equal(["Sci-Fi"], meta.GetProperty("genres").EnumerateArray().Select(g => g.GetString()));
        Assert.True(meta.GetProperty("abridged").GetBoolean());
        Assert.False(meta.GetProperty("explicit").GetBoolean());
    }

    [Fact]
    public void Matches_read_the_shapes_providers_send()
    {
        var list = BookMatch.ListFrom(JsonDocument.Parse("""
            [{"title":" Dune ","author":"Frank Herbert","publishedYear":1965,"genres":"Sci-Fi, Classics",
              "series":[{"series":"Dune","sequence":1},{"sequence":"2"}],"explicit":true,"cover":""},
             {"title":"Dune Messiah","genres":["Sci-Fi","sci-fi","Space"],"series":"Dune","publishedYear":"1969"},
             "junk"]
            """).RootElement);
        Assert.Equal(2, list.Count);
        Assert.Equal("Dune", list[0].Title);
        Assert.Equal("1965", list[0].PublishedYear);
        Assert.Equal(["Sci-Fi", "Classics"], list[0].Genres);
        Assert.Equal([new BookEdit.SeriesEntry("Dune", "1")], list[0].Series);
        Assert.True(list[0].Explicit);
        Assert.Null(list[0].Cover);
        Assert.Null(list[0].Abridged);
        Assert.Equal(["Sci-Fi", "Space"], list[1].Genres);
        Assert.Equal([new BookEdit.SeriesEntry("Dune", "")], list[1].Series);
    }

    [Fact]
    public void Providers_are_read_for_books_and_covers()
    {
        var providers = MatchProviders.From(JsonDocument.Parse("""
            {"providers":{"books":[{"value":"audible","text":"Audible.com"},{"value":"google"},{"text":"no value"}],
                          "booksCovers":[{"value":"best","text":"Best"}],"podcasts":[]}}
            """).RootElement);
        Assert.Equal([new MatchProvider("audible", "Audible.com"), new MatchProvider("google", "google")], providers.Books);
        Assert.Equal([new MatchProvider("best", "Best")], providers.Covers);
    }

    [Fact]
    public async Task Edit_calls_go_to_the_right_addresses()
    {
        var server = new FakeServer(s => s.Url.AbsolutePath switch
        {
            "/login" => FakeServer.Json(FakeServer.LoginJson()),
            "/api/search/books" => FakeServer.Json("""[{"title":"Dune"}]"""),
            "/api/search/covers" => FakeServer.Json("""{"results":["https://x/1.jpg","https://x/1.jpg","https://x/2.jpg"]}"""),
            "/api/search/providers" => FakeServer.Json("""{"providers":{"books":[],"booksCovers":[]}}"""),
            _ => FakeServer.Status(HttpStatusCode.OK),
        });
        var client = new TestClient(server).Client;
        await client.LoginAsync("https://abs.example.com", "claire", "pw");
        server.Requests.Clear();

        await client.UpdateItemAsync("b1", BookEdit.From(Book(SampleBook)));
        await client.SetCoverAsync("b1", "https://x/1.jpg");
        var matches = await client.SearchBooksAsync("Dune", "Frank Herbert", "audible", "b1");
        var covers = await client.SearchCoversAsync("Dune", "", "best");
        await client.MatchProvidersAsync();

        Assert.Equal(["PATCH /api/items/b1/media", "POST /api/items/b1/cover", "GET /api/search/books", "GET /api/search/covers",
                      "GET /api/search/providers"],
            server.Requests.Select(r => $"{r.Method} {r.Url.AbsolutePath}"));
        Assert.Equal("https://x/1.jpg", JsonDocument.Parse(server.Requests[1].Body!).RootElement.GetProperty("url").GetString());
        Assert.Contains("provider=audible", server.Requests[2].Url.Query);
        Assert.Contains("id=b1", server.Requests[2].Url.Query);
        Assert.Equal("Dune", matches.Single().Title);
        Assert.Equal(["https://x/1.jpg", "https://x/2.jpg"], covers);
    }
}
