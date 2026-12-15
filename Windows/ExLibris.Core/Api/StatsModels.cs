using System.Globalization;
using System.Text.Json.Serialization;

namespace ExLibris.Core.Api;

/// <summary>What api/me/listening-stats returns: seconds listened, in total, today, per day and per book.</summary>
public sealed class ListeningStats
{
    public double TotalTime { get; init; }
    public double Today { get; init; }
    public Dictionary<string, double> Days { get; init; } = [];
    public Dictionary<string, StatsBook> Items { get; init; } = [];

    public static string DayKey(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public double SecondsOn(DateOnly day) => Days.GetValueOrDefault(DayKey(day));

    /// <summary>The last <paramref name="count"/> days, oldest first, ending with <paramref name="today"/>.</summary>
    public List<StatsDay> LastDays(DateOnly today, int count) =>
        Enumerable.Range(0, count).Reverse()
            .Select(back => today.AddDays(-back))
            .Select(day => new StatsDay(day, SecondsOn(day)))
            .ToList();

    /// <summary>Days in a row with listening, ending today, or yesterday when nothing has been heard yet today.</summary>
    public int Streak(DateOnly today)
    {
        var day = SecondsOn(today) > 0 ? today : today.AddDays(-1);
        var count = 0;
        while (SecondsOn(day) > 0)
        {
            count++;
            day = day.AddDays(-1);
        }
        return count;
    }

    /// <summary>Books heard for at least a minute, most listened first.</summary>
    public List<StatsBook> MostListened(int limit = 10) =>
        Items.Values.Where(b => b.TimeListening >= 60)
            .OrderByDescending(b => b.TimeListening)
            .Take(limit)
            .ToList();

    /// <summary>Like ShortDuration, but anything under half a minute reads "0m".</summary>
    public static string Duration(double seconds) =>
        seconds >= 30 ? Text.TextFormat.ShortDuration(seconds) : "0m";

    /// <summary>The gap between the chart's grid lines, in minutes, for the busiest day shown.</summary>
    public static double TickMinutes(IEnumerable<StatsDay> days)
    {
        var most = days.Select(d => d.Seconds).DefaultIfEmpty(0).Max() / 60;
        return most switch
        {
            < 45 => 15,
            < 120 => 30,
            < 360 => 60,
            _ => 120,
        };
    }
}

/// <summary>One day's listening. Get-only properties, because the XAML compiler writes setters for init ones.</summary>
public sealed record StatsDay
{
    public StatsDay(DateOnly date, double seconds)
    {
        Date = date;
        Seconds = seconds;
    }

    public DateOnly Date { get; }
    public double Seconds { get; }
}

public sealed class StatsBook
{
    public string Id { get; init; } = "";
    public double TimeListening { get; init; }
    public StatsMetadata? MediaMetadata { get; init; }

    [JsonIgnore] public string Title => BookTitle.Clean(MediaMetadata?.Title ?? "Untitled");

    [JsonIgnore]
    public string? Author
    {
        get
        {
            var names = MediaMetadata?.Authors.Select(a => a.Name).Where(n => !string.IsNullOrWhiteSpace(n)).ToList() ?? [];
            if (names.Count > 0) return string.Join(", ", names);
            return string.IsNullOrWhiteSpace(MediaMetadata?.Author) ? null : MediaMetadata.Author;
        }
    }
}

public sealed class StatsMetadata
{
    public string? Title { get; init; }

    /// <summary>Podcasts have one author line instead of a list.</summary>
    public string? Author { get; init; }

    [JsonConverter(typeof(LossyListConverter<StatsAuthor>))]
    public List<StatsAuthor> Authors { get; init; } = [];
}

public sealed class StatsAuthor
{
    public string Name { get; init; } = "";
}
