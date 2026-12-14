using System.Text.Json;
using ExLibris.Core.Api;

namespace ExLibris.Tests;

public class ItemModelTests
{
    private const string Book = """
        {"id":"li1","libraryId":"lib1","mediaType":"book","addedAt":1700000000000,
         "media":{"metadata":{"title":"The Hobbit (Unabridged)","authorName":"J. R. R. Tolkien","seriesName":"Middle-earth #1",
                  "publishedYear":1937},"duration":36000,"numTracks":2,"ebookFormat":"EPUB"}}
        """;

    [Fact]
    public void A_minified_book_reads_with_tidy_title_and_ebook_kind()
    {
        var item = JsonSerializer.Deserialize<LibraryItem>(Book, Json.Options)!;
        Assert.Equal("The Hobbit", item.Title);
        Assert.Equal("J. R. R. Tolkien", item.Author);
        Assert.Equal("1937", item.Media.Metadata.PublishedYear);
        Assert.Equal("epub", item.Media.EbookKind);
        Assert.True(item.Media.HasAudio);
        Assert.True(item.IsInSeries);
    }

    [Fact]
    public void Shelves_keep_item_rows_and_skip_what_does_not_fit()
    {
        var json = $$$"""
            [{"id":"continue-listening","label":"Continue Listening","type":"book","entities":[{{{Book}}}, {"id":"broken"}]},
             {"id":"recent-series","label":"Recent Series","type":"series","entities":[{"id":"s1","name":"Series"}]},
             {"label":"No id","type":"book","entities":[]},
             {"id":"newest-episodes","label":"Newest Episodes","type":"episode","entities":[
               {"id":"pod1","mediaType":"podcast","media":{"metadata":{"title":"A Podcast","author":"Host"}},
                "recentEpisode":{"id":"ep1","title":"Episode One"}}]}]
            """;
        var shelves = JsonSerializer.Deserialize<HomeShelfList>(json, Json.Options)!;

        Assert.Equal(["continue-listening", "recent-series", "newest-episodes"], shelves.Select(s => s.Id));
        Assert.Equal("li1", Assert.Single(shelves[0].Items).Id);
        Assert.Empty(shelves[1].Items);
        Assert.Equal("Episode One", shelves[2].Items[0].RecentEpisode!.DisplayTitle);
        Assert.Equal("Host", shelves[2].Items[0].Author);
    }

    [Fact]
    public void Series_reads_as_a_list_or_a_single_object()
    {
        var list = JsonSerializer.Deserialize<Metadata>("""{"series":[{"id":"s1","name":"A","sequence":"1"},{"id":"s2","name":"B","sequence":2.5}]}""", Json.Options)!;
        var one = JsonSerializer.Deserialize<Metadata>("""{"series":{"id":"s1","name":"A","sequence":null}}""", Json.Options)!;
        var none = JsonSerializer.Deserialize<Metadata>("""{"title":"x"}""", Json.Options)!;
        Assert.Equal(["1", "2.5"], list.Series.Select(s => s.Sequence));
        Assert.Equal("A", Assert.Single(one.Series).Name);
        Assert.Empty(none.Series);
    }

    [Theory]
    [InlineData("Dune (Unabridged)", false, "Dune")]
    [InlineData("Dune [Unabridged Edition]", false, "Dune")]
    [InlineData("Dune - Unabridged", false, "Dune")]
    [InlineData("Dune: Unabridged Audiobook", false, "Dune")]
    [InlineData("Unabridged", false, "Unabridged")]
    [InlineData("Dune", true, "Dune (Abridged)")]
    [InlineData("Dune (Abridged)", true, "Dune (Abridged)")]
    public void Titles_drop_unabridged_and_call_out_abridged(string raw, bool abridged, string expected)
    {
        Assert.Equal(expected, BookTitle.Clean(raw, abridged));
    }

    [Fact]
    public void Abridged_is_spotted_in_the_subtitle_but_not_unabridged()
    {
        LibraryItem With(string subtitle) => JsonSerializer.Deserialize<LibraryItem>(
            """{"id":"x","mediaType":"book","media":{"metadata":{"title":"T","subtitle":"SUB"}}}""".Replace("SUB", subtitle),
            Json.Options)!;
        Assert.True(With("An Abridged Reading").IsAbridged);
        Assert.False(With("Unabridged").IsAbridged);
    }
}
