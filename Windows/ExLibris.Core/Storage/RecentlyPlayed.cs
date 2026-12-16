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
