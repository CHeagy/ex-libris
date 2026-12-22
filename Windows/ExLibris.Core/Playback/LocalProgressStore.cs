using System.Text.Json;
using ExLibris.Core.Api;
using ExLibris.Core.Diagnostics;

namespace ExLibris.Core.Playback;

public sealed class LocalProgressEntry
{
    public string ItemId { get; set; } = "";
    public string? EpisodeId { get; set; }
    public double CurrentTime { get; set; }
    public double Duration { get; set; }
    public double UpdatedAt { get; set; }
    public bool Pending { get; set; }
    public double UnsentListening { get; set; }
}

public sealed class LocalProgressStore(string file)
{
    private string _file = file;
    private Dictionary<string, LocalProgressEntry> _entries = Load(file);
    private bool _flushing;

    /// <summary>Switches to another account's saved progress.</summary>
    public void Open(string file)
    {
        _file = file;
        _entries = Load(file);
    }

    public static double NowMillis => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    public LocalProgressEntry? Entry(string itemId, string? episodeId) =>
        _entries.GetValueOrDefault(MediaProgress.KeyFor(itemId, episodeId));

    public bool HasPending => _entries.Values.Any(e => e.Pending);

    public void Record(string itemId, string? episodeId, double currentTime, double duration, bool pending, double addListening = 0)
    {
        var key = MediaProgress.KeyFor(itemId, episodeId);
        var unsent = (_entries.GetValueOrDefault(key)?.UnsentListening ?? 0) + addListening;
        _entries[key] = new LocalProgressEntry
        {
            ItemId = itemId, EpisodeId = episodeId, CurrentTime = currentTime, Duration = duration,
            UpdatedAt = NowMillis, Pending = pending, UnsentListening = unsent > 0 ? unsent : 0,
        };
        Save();
    }

    public void MarkSynced(string itemId, string? episodeId, double listening)
    {
        if (Entry(itemId, episodeId) is not { } entry) return;
        entry.Pending = false;
        var left = entry.UnsentListening - listening;
        entry.UnsentListening = left > 0.5 ? left : 0;
        Save();
    }

    public void Remove(string itemId, string? episodeId)
    {
        if (_entries.Remove(MediaProgress.KeyFor(itemId, episodeId))) Save();
    }

    public void Clear()
    {
        _entries = [];
        Save();
    }

    public async Task<bool> FlushPendingAsync(Func<string, string?, MediaProgress?> serverProgress,
                                             Func<LocalProgressEntry, Task> send)
    {
        if (_flushing || !HasPending) return false;
        _flushing = true;
        var sent = false;
        try
        {
            foreach (var entry in _entries.Values.Where(e => e.Pending).ToList())
            {
                if (serverProgress(entry.ItemId, entry.EpisodeId) is { } server && (server.LastUpdate ?? 0) > entry.UpdatedAt)
                {
                    entry.Pending = false;
                    continue;
                }
                try
                {
                    await send(entry);
                    entry.Pending = false;
                    sent = true;
                }
                catch (Exception e)
                {
                    Log.Info($"Saved progress not sent yet: {e.Message}");
                    break;
                }
            }
        }
        finally
        {
            _flushing = false;
            Save();
        }
        return sent;
    }

    private static Dictionary<string, LocalProgressEntry> Load(string file)
    {
        try
        {
            if (File.Exists(file))
                return JsonSerializer.Deserialize<Dictionary<string, LocalProgressEntry>>(File.ReadAllText(file), Json.Options) ?? [];
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            Log.Error("Couldn't read saved progress", e);
        }
        return [];
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            var temp = _file + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(_entries, Json.Options));
            File.Move(temp, _file, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Error("Couldn't save progress on this PC", e);
        }
    }
}
