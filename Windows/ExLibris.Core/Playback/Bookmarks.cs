using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using ExLibris.Core.Api;
using ExLibris.Core.Diagnostics;

namespace ExLibris.Core.Playback;

public sealed class Bookmark
{
    public required string LibraryItemId { get; init; }
    public string Title { get; set; } = "";
    public required double Time { get; init; }
    public double? CreatedAt { get; init; }

    [JsonIgnore] public string Id => $"{LibraryItemId}@{TimeParameter}";

    [JsonIgnore]
    public string TimeParameter => Time == Math.Round(Time)
        ? ((long)Time).ToString(CultureInfo.InvariantCulture)
        : Time.ToString("R", CultureInfo.InvariantCulture);

    [JsonIgnore] public string DisplayTitle => string.IsNullOrWhiteSpace(Title) ? "Bookmark" : Title;

    public Bookmark Copy(string? title = null) =>
        new() { LibraryItemId = LibraryItemId, Title = title ?? Title, Time = Time, CreatedAt = CreatedAt };
}

public enum BookmarkChangeKind { Create, Rename, Delete }

public sealed class BookmarkChange
{
    public BookmarkChangeKind Kind { get; init; }
    public required Bookmark Bookmark { get; init; }
}

public sealed class BookmarkStore
{
    private string _file;
    private List<Bookmark> _server = [];
    private List<BookmarkChange> _queue = [];
    private bool _flushing;

    public BookmarkStore(string file)
    {
        _file = file;
        Load();
        All = Applying(_queue, _server);
    }

    public IReadOnlyList<Bookmark> All { get; private set; }

    public int PendingCount => _queue.Count;

    public event Action? Changed;

    public IReadOnlyList<Bookmark> ForItem(string itemId) =>
        All.Where(b => b.LibraryItemId == itemId).OrderBy(b => b.Time).ToList();

    public Bookmark Add(string itemId, double time, string title)
    {
        time = Math.Max(0, Math.Floor(time));
        if (All.FirstOrDefault(b => b.LibraryItemId == itemId && b.Time == time) is { } existing) return existing;
        var bookmark = new Bookmark
        {
            LibraryItemId = itemId, Title = title.Trim(), Time = time,
            CreatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
        };
        Enqueue(new BookmarkChange { Kind = BookmarkChangeKind.Create, Bookmark = bookmark });
        return bookmark;
    }

    public bool Rename(Bookmark bookmark, string title)
    {
        title = title.Trim();
        if (title.Length == 0 || title == bookmark.Title) return false;
        Enqueue(new BookmarkChange { Kind = BookmarkChangeKind.Rename, Bookmark = bookmark.Copy(title) });
        return true;
    }

    public void Delete(Bookmark bookmark) =>
        Enqueue(new BookmarkChange { Kind = BookmarkChangeKind.Delete, Bookmark = bookmark.Copy() });

    private void Enqueue(BookmarkChange change)
    {
        _queue.Add(change);
        Rebuild();
        Save();
    }

    public void ApplyServer(IEnumerable<Bookmark> bookmarks)
    {
        _server = bookmarks.ToList();
        Rebuild();
        Save();
    }

    public async Task<bool> FlushAsync(Func<BookmarkChange, Task> send)
    {
        if (_flushing || _queue.Count == 0) return false;
        _flushing = true;
        var sent = false;
        try
        {
            while (_queue.Count > 0)
            {
                var change = _queue[0];
                try
                {
                    await send(change);
                    sent = true;
                }
                catch (ApiException e) when (e.Kind == ApiErrorKind.Http && e.Status is >= 400 and < 500)
                {
                    Log.Info($"Bookmark change refused by the server ({e.Status}), dropped");
                }
                catch (Exception e)
                {
                    Log.Info($"Bookmark changes not sent yet: {e.Message}");
                    break;
                }
                if (_queue.Count == 0 || _queue[0] != change) return sent;
                _queue.RemoveAt(0);
                _server = Applying([change], _server);
                Save();
            }
        }
        finally
        {
            _flushing = false;
        }
        return sent;
    }

    /// <summary>Switches to another account's saved bookmarks.</summary>
    public void Open(string file)
    {
        _file = file;
        _server = [];
        _queue = [];
        Load();
        Rebuild();
    }

    public void Reset()
    {
        _server = [];
        _queue = [];
        Rebuild();
        Save();
    }

    private void Rebuild()
    {
        All = Applying(_queue, _server);
        Changed?.Invoke();
    }

    private static List<Bookmark> Applying(IEnumerable<BookmarkChange> changes, List<Bookmark> list)
    {
        var result = list.Select(b => b.Copy()).ToList();
        foreach (var change in changes)
        {
            var b = change.Bookmark;
            var i = result.FindIndex(x => x.LibraryItemId == b.LibraryItemId && x.TimeParameter == b.TimeParameter);
            switch (change.Kind)
            {
                case BookmarkChangeKind.Create:
                    if (i >= 0) result[i].Title = b.Title; else result.Add(b.Copy());
                    break;
                case BookmarkChangeKind.Rename:
                    if (i >= 0) result[i].Title = b.Title;
                    break;
                case BookmarkChangeKind.Delete:
                    result.RemoveAll(x => x.LibraryItemId == b.LibraryItemId && x.TimeParameter == b.TimeParameter);
                    break;
            }
        }
        return result;
    }

    private sealed class Saved
    {
        public List<Bookmark> Server { get; set; } = [];
        public List<BookmarkChange> Queue { get; set; } = [];
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_file)) return;
            var saved = JsonSerializer.Deserialize<Saved>(File.ReadAllText(_file), Json.Options);
            _server = saved?.Server ?? [];
            _queue = saved?.Queue ?? [];
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            Log.Error("Couldn't read saved bookmarks", e);
        }
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            var temp = _file + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(new Saved { Server = _server, Queue = _queue }, Json.Options));
            File.Move(temp, _file, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Error("Couldn't save bookmarks on this PC", e);
        }
    }
}
