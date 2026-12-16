using System.Globalization;
using System.Text.RegularExpressions;

namespace ExLibris.Core.Storage;

/// <summary>
/// What a jump list entry, a second launch or a shortcut link (exlibris://…) asks the app to do. Jump list entries
/// use --listen, so they never clash with the --play test switch.
/// </summary>
public abstract partial record LaunchAction
{
    public const string Scheme = "exlibris";

    /// <summary>Carry on with the current book, or the one listened to last.</summary>
    public sealed record Resume : LaunchAction;
    public sealed record Play(string ItemId, string? EpisodeId) : LaunchAction;
    public sealed record Pause : LaunchAction;
    public sealed record PlayPause : LaunchAction;
    /// <summary>Back (-1) or forward (+1), by the given seconds or the Skip setting.</summary>
    public sealed record Skip(int Direction, double? Seconds) : LaunchAction;
    public sealed record Chapter(int Direction) : LaunchAction;
    /// <summary>A timer for the minutes given, to the end of the chapter, or (neither) off.</summary>
    public sealed record Sleep(int? Minutes, bool EndOfChapter) : LaunchAction;
    /// <summary>A rate, or a step (+1 faster, -1 slower) through the speed choices.</summary>
    public sealed record Speed(double? Rate, int Step) : LaunchAction;
    /// <summary>A level from 0 to 1, or a step (+1 up, -1 down) of 5%.</summary>
    public sealed record Volume(double? Level, int Step) : LaunchAction;
    public sealed record Mute : LaunchAction;
    public sealed record MiniPlayer : LaunchAction;
    public sealed record Open : LaunchAction;
    public sealed record ShowItem(string ItemId) : LaunchAction;
    /// <summary>Only from the command line (the uninstaller uses it), never from a link.</summary>
    public sealed record Quit : LaunchAction;

    /// <summary>Whether doing this brings the main window up; playback commands work quietly.</summary>
    public static bool ShowsWindow(LaunchAction? action) => action is Open or ShowItem;

    public static string[] PlayArguments(string itemId, string? episodeId) =>
        episodeId is null ? ["--listen", itemId] : ["--listen", itemId, "--episode", episodeId];

    /// <summary>The shortcut link that plays this book or episode.</summary>
    public static string PlayLink(string itemId, string? episodeId) =>
        $"{Scheme}://play/{Uri.EscapeDataString(itemId)}" + (episodeId is null ? "" : "/" + Uri.EscapeDataString(episodeId));

    /// <summary>Whether the command line carries a shortcut link.</summary>
    public static bool HasLink(IReadOnlyList<string> args) => args.Any(IsLink);

    private static bool IsLink(string arg) => arg.StartsWith(Scheme + ":", StringComparison.OrdinalIgnoreCase);

    /// <summary>Reads the command line words; the program's own path may come first.</summary>
    public static LaunchAction? Parse(IReadOnlyList<string> args)
    {
        string? item = null, episode = null;
        var resume = false;
        for (var i = 0; i < args.Count; i++)
        {
            if (IsLink(args[i])) return ParseLink(args[i]);
            switch (args[i])
            {
                case "--resume":
                    resume = true;
                    break;
                case "--quit":
                    return new Quit();
                case "--listen" when i + 1 < args.Count:
                    item = args[++i];
                    break;
                case "--episode" when i + 1 < args.Count:
                    episode = args[++i];
                    break;
            }
        }
        if (!string.IsNullOrWhiteSpace(item)) return new Play(item, string.IsNullOrWhiteSpace(episode) ? null : episode);
        return resume ? new Resume() : null;
    }

    /// <summary>
    /// Reads a shortcut link such as exlibris://sleep/30. Anything it doesn't recognise gives null: links can come
    /// from anywhere (a web page can open one), so they only ever control playback and open pages.
    /// </summary>
    public static LaunchAction? ParseLink(string? link)
    {
        if (string.IsNullOrWhiteSpace(link) || link.Length > 500) return null;
        if (!Uri.TryCreate(link.Trim(), UriKind.Absolute, out var uri) || !uri.Scheme.Equals(Scheme, StringComparison.OrdinalIgnoreCase))
            return null;
        // exlibris://sleep/30 has "sleep" as its host; exlibris:sleep/30 has it in the path.
        var words = $"{uri.Host}/{uri.AbsolutePath}".Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Select(Uri.UnescapeDataString).ToArray();
        if (words.Length == 0) return null;
        var command = words[0].ToLowerInvariant();
        var rest = words.Length > 1 ? words[1] : null;
        var more = words.Length > 2 ? words[2] : null;
        if (words.Length > 3) return null;

        return command switch
        {
            "play" when rest is null => new Resume(),
            "play" when IsId(rest) && (more is null || IsId(more)) => new Play(rest, more),
            "resume" when rest is null => new Resume(),
            "pause" when rest is null => new Pause(),
            "play-pause" or "playpause" when rest is null => new PlayPause(),
            "back" or "forward" when rest is null => new Skip(command == "back" ? -1 : 1, null),
            "back" or "forward" when more is null && Number(rest, 1, 3600) is { } seconds => new Skip(command == "back" ? -1 : 1, seconds),
            "next-chapter" when rest is null => new Chapter(1),
            "previous-chapter" when rest is null => new Chapter(-1),
            "sleep" when more is null => rest?.ToLowerInvariant() switch
            {
                "off" => new Sleep(null, false),
                "end-of-chapter" or "chapter" => new Sleep(null, true),
                _ => Number(rest, 1, 720) is { } minutes && minutes == Math.Floor(minutes) ? new Sleep((int)minutes, false) : null,
            },
            "speed" when more is null => rest?.ToLowerInvariant() switch
            {
                "faster" or "up" => new Speed(null, 1),
                "slower" or "down" => new Speed(null, -1),
                _ => Number(rest, 0.5, 3) is { } rate ? new Speed(rate, 0) : null,
            },
            "volume" when more is null => rest?.ToLowerInvariant() switch
            {
                "up" => new Volume(null, 1),
                "down" => new Volume(null, -1),
                _ => Number(rest, 0, 100) is { } level ? new Volume(level / 100, 0) : null,
            },
            "mute" when rest is null => new Mute(),
            "mini-player" or "mini" when rest is null => new MiniPlayer(),
            "open" when rest is null => new Open(),
            "book" or "item" when IsId(rest) && more is null => new ShowItem(rest),
            _ => null,
        };
    }

    private static bool IsId([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] string? text) => text is not null && IdPattern().IsMatch(text);

    private static double? Number(string? text, double min, double max) =>
        double.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n) && n >= min && n <= max ? n : null;

    [GeneratedRegex("^[A-Za-z0-9_-]{1,100}$")]
    private static partial Regex IdPattern();

    /// <summary>Quotes words for a command line the way Windows splits them back.</summary>
    public static string Join(IEnumerable<string> args) => string.Join(" ", args.Select(Quote));

    private static string Quote(string arg)
    {
        if (arg.Length > 0 && arg.All(c => !char.IsWhiteSpace(c) && c != '"')) return arg;
        var sb = new System.Text.StringBuilder("\"");
        var slashes = 0;
        foreach (var c in arg)
        {
            if (c == '\\') { slashes++; continue; }
            sb.Append('\\', c == '"' ? slashes * 2 + 1 : slashes);
            slashes = 0;
            sb.Append(c);
        }
        sb.Append('\\', slashes * 2).Append('"');
        return sb.ToString();
    }
}

/// <summary>The shortcut links, as Settings lists them.</summary>
public static class ShortcutLinks
{
    public sealed record Link(string Address, string Description);

    public static readonly IReadOnlyList<Link> All =
    [
        new("exlibris://play", "Play: carries on with the current book, or the one you listened to last"),
        new("exlibris://pause", "Pause"),
        new("exlibris://play-pause", "Play or pause"),
        new("exlibris://back", "Skip back, by your Skip back setting"),
        new("exlibris://back/60", "Skip back 60 seconds (any number up to 3600)"),
        new("exlibris://forward", "Skip forward, by your Skip forward setting"),
        new("exlibris://forward/60", "Skip forward 60 seconds (any number up to 3600)"),
        new("exlibris://previous-chapter", "Previous chapter"),
        new("exlibris://next-chapter", "Next chapter"),
        new("exlibris://sleep/30", "Sleep timer for 30 minutes (any number up to 720)"),
        new("exlibris://sleep/end-of-chapter", "Sleep timer to the end of the chapter"),
        new("exlibris://sleep/off", "Turn the sleep timer off"),
        new("exlibris://speed/1.5", "Playback speed (0.5 to 3)"),
        new("exlibris://speed/faster", "Faster (or speed/slower)"),
        new("exlibris://volume/50", "Volume, from 0 to 100"),
        new("exlibris://volume/up", "Volume up 5% (or volume/down)"),
        new("exlibris://mute", "Mute or unmute"),
        new("exlibris://mini-player", "Open the mini player"),
        new("exlibris://open", "Open the Ex Libris window"),
        new("exlibris://play/BOOK-ID", "Play a particular book: a book's menu has Copy Shortcut Link"),
        new("exlibris://book/BOOK-ID", "Open a book's page"),
    ];
}
