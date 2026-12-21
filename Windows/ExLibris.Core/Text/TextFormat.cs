using System.Globalization;
using System.Text.RegularExpressions;

namespace ExLibris.Core.Text;

public static partial class TextFormat
{
    public static string ShortDuration(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds <= 0) return "";
        var total = (long)seconds;
        long h = total / 3600, m = total % 3600 / 60;
        if (h > 0) return m > 0 ? $"{h}h {m}m" : $"{h}h";
        return m > 0 ? $"{m}m" : "<1m";
    }

    public static string FileSize(long bytes) => bytes switch
    {
        >= 1L << 30 => $"{bytes / (double)(1L << 30):0.0} GB",
        >= 1L << 20 => $"{bytes / (double)(1L << 20):0} MB",
        _ => $"{Math.Max(1, bytes / 1024)} KB",
    };

    public static string Clock(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0) seconds = 0;
        var t = TimeSpan.FromSeconds(Math.Floor(seconds));
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }

    /// <summary>A chapter's length: "56m23s long", "1h0m5s long", "8s long".</summary>
    public static string Length(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0) seconds = 0;
        var total = (long)Math.Floor(seconds);
        long h = total / 3600, m = total % 3600 / 60, s = total % 60;
        var text = h > 0 ? $"{h}h{m}m{s}s" : m > 0 ? $"{m}m{s}s" : $"{s}s";
        return text + " long";
    }

    /// <summary>A chapter's start and length: "0:29 / 56m23s long".</summary>
    public static string StartAndLength(double start, double length) => $"{Clock(start)} / {Length(length)}";

    /// <summary>A time as a screen reader should say it: "1 hour 3 minutes 5 seconds".</summary>
    public static string Spoken(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0) seconds = 0;
        var total = (long)Math.Floor(seconds);
        long h = total / 3600, m = total % 3600 / 60, s = total % 60;
        var parts = new List<string>();
        if (h > 0) parts.Add(h == 1 ? "1 hour" : $"{h} hours");
        if (m > 0) parts.Add(m == 1 ? "1 minute" : $"{m} minutes");
        if (s > 0 || parts.Count == 0) parts.Add(s == 1 ? "1 second" : $"{s} seconds");
        return string.Join(" ", parts);
    }

    public static string Count(int n, string noun) =>
        n == 1 ? $"1 {noun}" : $"{n.ToString("N0", CultureInfo.CurrentCulture)} {noun}s";

    public static string Relative(DateTimeOffset? date, DateTimeOffset now)
    {
        if (date is not { } d) return "never";
        var ago = now - d;
        if (ago < TimeSpan.FromMinutes(1)) return "just now";
        if (ago < TimeSpan.FromHours(1)) return $"{(int)ago.TotalMinutes} min ago";
        if (ago < TimeSpan.FromDays(1)) return $"{(int)ago.TotalHours} hr ago";
        if (ago < TimeSpan.FromDays(2)) return "yesterday";
        if (ago < TimeSpan.FromDays(31)) return $"{(int)ago.TotalDays} days ago";
        if (ago < TimeSpan.FromDays(365)) return ago.TotalDays < 61 ? "1 month ago" : $"{(int)(ago.TotalDays / 30.4)} months ago";
        return ago.TotalDays < 730 ? "1 year ago" : $"{(int)(ago.TotalDays / 365.25)} years ago";
    }

    public static string Dot(params string?[] parts) => string.Join(" · ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));

    public static string StripHtml(string? html)
    {
        if (string.IsNullOrEmpty(html)) return "";
        var s = LineBreak().Replace(html, "\n");
        s = s.Replace("</p>", "\n\n", StringComparison.OrdinalIgnoreCase);
        s = Tag().Replace(s, "");
        s = System.Net.WebUtility.HtmlDecode(s);
        s = ManyBlankLines().Replace(s, "\n\n");
        return s.Trim();
    }

    public static string Initials(string name) =>
        string.Concat(name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(w => char.ToUpper(w[0], CultureInfo.CurrentCulture)));

    [GeneratedRegex(@"<br\s*/?>", RegexOptions.IgnoreCase)] private static partial Regex LineBreak();
    [GeneratedRegex(@"<[^>]+>")] private static partial Regex Tag();
    [GeneratedRegex(@"\n{3,}")] private static partial Regex ManyBlankLines();
}
