using System.Text.Json;
using ExLibris.Core.Api;

namespace ExLibris.Tests;

public sealed class StatsTests
{
    private static ListeningStats Read(string json) => JsonSerializer.Deserialize<ListeningStats>(json, Json.Options)!;

    private static readonly DateOnly Today = new(2026, 12, 14);

    private const string Sample = """
        {"totalTime":90061.5,"today":1800,"dayOfWeek":{"Monday":1800},
         "days":{"2026-12-14":1800,"2026-12-13":600,"2026-12-12":20,"2026-12-10":3600,"2026-11-01":7200},
         "items":{
           "b1":{"id":"b1","timeListening":7200,"mediaMetadata":{"title":"Dune (Unabridged)","authors":[{"id":"a1","name":"Frank Herbert"},{"name":null}]}},
           "b2":{"id":"b2","timeListening":59,"mediaMetadata":{"title":"Short"}},
           "p1":{"id":"p1","timeListening":3600,"mediaMetadata":{"title":"A Podcast","author":"Host"}},
           "b3":{"id":"b3","timeListening":120,"mediaMetadata":null}},
         "recentSessions":[]}
        """;

    [Fact]
    public void Reads_the_server_answer()
    {
        var stats = Read(Sample);
        Assert.Equal(90061.5, stats.TotalTime);
        Assert.Equal(1800, stats.Today);
        Assert.Equal(5, stats.Days.Count);
        Assert.Equal("Dune", stats.Items["b1"].Title);
        Assert.Equal("Frank Herbert", stats.Items["b1"].Author);
        Assert.Equal("Host", stats.Items["p1"].Author);
        Assert.Equal("Untitled", stats.Items["b3"].Title);
        Assert.Null(stats.Items["b3"].Author);
    }

    [Fact]
    public void Last_days_run_oldest_first_and_fill_gaps_with_zero()
    {
        var days = Read(Sample).LastDays(Today, 7);
        Assert.Equal(7, days.Count);
        Assert.Equal(new DateOnly(2026, 12, 8), days[0].Date);
        Assert.Equal(Today, days[^1].Date);
        Assert.Equal(1800, days[^1].Seconds);
        Assert.Equal(0, days[^4].Seconds);
        Assert.Equal(3600 + 20 + 600 + 1800, days.Sum(d => d.Seconds));
    }

    [Fact]
    public void Streak_counts_days_in_a_row()
    {
        var stats = Read(Sample);
        Assert.Equal(3, stats.Streak(Today));
        // Nothing yet today: the streak up to yesterday still counts.
        Assert.Equal(1, stats.Streak(new DateOnly(2026, 12, 11)));
        Assert.Equal(0, stats.Streak(new DateOnly(2026, 12, 20)));
        Assert.Equal(0, Read("""{"totalTime":0,"today":0,"days":{},"items":{}}""").Streak(Today));
    }

    [Fact]
    public void Most_listened_skips_books_under_a_minute()
    {
        var books = Read(Sample).MostListened();
        Assert.Equal(["b1", "p1", "b3"], books.Select(b => b.Id));
        Assert.Single(Read(Sample).MostListened(limit: 1));
    }

    [Fact]
    public void Durations_and_chart_steps()
    {
        Assert.Equal("0m", ListeningStats.Duration(0));
        Assert.Equal("0m", ListeningStats.Duration(29));
        Assert.Equal("<1m", ListeningStats.Duration(45));
        Assert.Equal("1h 30m", ListeningStats.Duration(5400));
        Assert.Equal("25h 1m", ListeningStats.Duration(90061.5));

        static List<StatsDay> Most(double minutes) => [new(Today, minutes * 60), new(Today.AddDays(-1), 0)];
        Assert.Equal(15, ListeningStats.TickMinutes([]));
        Assert.Equal(15, ListeningStats.TickMinutes(Most(44)));
        Assert.Equal(30, ListeningStats.TickMinutes(Most(45)));
        Assert.Equal(60, ListeningStats.TickMinutes(Most(200)));
        Assert.Equal(120, ListeningStats.TickMinutes(Most(400)));
    }

    [Fact]
    public async Task Asks_the_right_address()
    {
        var server = new FakeServer(s => s.Url.AbsolutePath == "/login"
            ? FakeServer.Json(FakeServer.LoginJson())
            : FakeServer.Json(Sample));
        var client = new TestClient(server).Client;
        await client.LoginAsync("https://abs.example.com", "claire", "pw");
        server.Requests.Clear();
        var stats = await client.ListeningStatsAsync();
        Assert.Equal(1800, stats.Today);
        Assert.Equal(["GET /api/me/listening-stats"], server.Requests.Select(r => $"{r.Method} {r.Url.AbsolutePath}"));
    }
}
