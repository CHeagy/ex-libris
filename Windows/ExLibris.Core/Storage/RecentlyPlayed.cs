using System.Text.Json;

namespace ExLibris.Core.Storage;

public sealed record RecentEntry(string ItemId, string? EpisodeId, string Title);

/// <summary>The books (or episodes) played most recently, newest first, for the taskbar jump list.</summary>
public sealed class RecentlyPlayed
{
    public const int Limit = 8;

    private readonly List<RecentEntry> _entries;

    public RecentlyPlayed(IEnumerable<RecentEntry>? entries = null) => _entries = (entries ?? []).Take(Limit).ToList();

    public IReadOnlyList<RecentEntry> Entries => _entries;

    /// <summary>Puts this one first, dropping any older copy of it.</summary>
    public bool Add(RecentEntry entry)
    {
        if (_entries.Count > 0 && _entries[0] == entry) return false;
        _entries.RemoveAll(e => Same(e, entry.ItemId, entry.EpisodeId));
        _entries.Insert(0, entry);
        if (_entries.Count > Limit) _entries.RemoveRange(Limit, _entries.Count - Limit);
        return true;
    }

    public bool Remove(string itemId, string? episodeId) => _entries.RemoveAll(e => Same(e, itemId, episodeId)) > 0;

    public void Clear() => _entries.Clear();

    private static bool Same(RecentEntry e, string itemId, string? episodeId) =>
        e.ItemId == itemId && (e.EpisodeId ?? "") == (episodeId ?? "");

    public string ToJson() => JsonSerializer.Serialize(_entries);

    public static RecentlyPlayed FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new();
        try
        {
            var list = JsonSerializer.Deserialize<List<RecentEntry>>(json) ?? [];
            return new(list.Where(e => !string.IsNullOrEmpty(e?.ItemId) && e.Title is not null));
        }
        catch (JsonException) { return new(); }
    }
}

/// <summary>What a jump list entry, or a second launch, asks the app to do (--listen, so it never clashes with the --play test switch).</summary>
public abstract record LaunchAction
{
    public sealed record Resume : LaunchAction;
    public sealed record Play(string ItemId, string? EpisodeId) : LaunchAction;

    public static string[] PlayArguments(string itemId, string? episodeId) =>
        episodeId is null ? ["--listen", itemId] : ["--listen", itemId, "--episode", episodeId];

    /// <summary>Reads the command line words; the program's own path may come first.</summary>
    public static LaunchAction? Parse(IReadOnlyList<string> args)
    {
        string? item = null, episode = null;
        var resume = false;
        for (var i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--resume":
                    resume = true;
                    break;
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
