using System.Globalization;
using System.Text.RegularExpressions;

namespace ExLibris.Core.Text;

public static partial class TextFormat
{
    /// <summary>"12h 5m", "3h", "45m", "&lt;1m"; empty for nothing. Like shortDuration in ExLibrisApp.swift.</summary>
    public static string ShortDuration(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds <= 0) return "";
        var total = (long)seconds;
        long h = total / 3600, m = total % 3600 / 60;
        if (h > 0) return m > 0 ? $"{h}h {m}m" : $"{h}h";
        return m > 0 ? $"{m}m" : "<1m";
    }

    /// <summary>"4:05" or "1:02:03", for chapter lengths and positions.</summary>
    /// <summary>"412 MB", "1.3 GB", "820 KB"</summary>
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

    /// <summary>"1 book", "3 books".</summary>
    public static string Count(int n, string noun) =>
        n == 1 ? $"1 {noun}" : $"{n.ToString("N0", CultureInfo.CurrentCulture)} {noun}s";

    /// <summary>Joins the parts that aren't empty with " · ".</summary>
    public static string Dot(params string?[] parts) => string.Join(" · ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));

    /// <summary>
    /// Plain text from the simple HTML Audiobookshelf keeps in descriptions: line breaks and
    /// paragraphs kept, tags dropped, common entities decoded. Like strippingHTML in ItemDetailView.swift.
    /// </summary>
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

    /// <summary>"AB" for "Ann Brown"; the first letters of the first two words.</summary>
    public static string Initials(string name) =>
        string.Concat(name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(w => char.ToUpper(w[0], CultureInfo.CurrentCulture)));

    [GeneratedRegex(@"<br\s*/?>", RegexOptions.IgnoreCase)] private static partial Regex LineBreak();
    [GeneratedRegex(@"<[^>]+>")] private static partial Regex Tag();
    [GeneratedRegex(@"\n{3,}")] private static partial Regex ManyBlankLines();
}
