using System.Text.Json;
using ExLibris.Core.Api;
using ExLibris.Core.Diagnostics;

namespace ExLibris.Core.Downloads;

/// <summary>A book's EPUB or PDF saved on this PC.</summary>
public sealed class SavedEbook
{
    public string ItemId { get; set; } = "";
    public string Title { get; set; } = "";
    public string? Author { get; set; }
    public string Format { get; set; } = "";
    public string FileName { get; set; } = "";
    public long Bytes { get; set; }
    public DateTimeOffset SavedAt { get; set; }
    /// <summary>Whether the book also has audio.</summary>
    public bool HasAudio { get; set; }
}

/// <summary>
/// Books' EPUB and PDF files, kept under %LOCALAPPDATA%\ExLibris\Ebooks once opened (or with
/// Download on books that have no audio) so they read offline. The file part of
/// ExLibris/Reader/EbookStore.swift; your place in each arrives with the reader. Used from one thread.
/// </summary>
public sealed class EbookFiles
{
    /// <summary>The formats the reader opens.</summary>
    public static readonly HashSet<string> ReadableFormats = ["epub", "pdf"];

    private readonly AbsClient _api;
    private readonly string _manifest;
    private Dictionary<string, SavedEbook> _saved;
    private readonly HashSet<string> _saving = [];

    public EbookFiles(AbsClient api, string folder)
    {
        _api = api;
        Folder = folder;
        _manifest = Path.Combine(folder, "ebooks.json");
        _saved = Load(_manifest);
    }

    public event Action? Changed;

    public string Folder { get; }

    public IReadOnlyList<SavedEbook> Saved => [.. _saved.Values.OrderByDescending(e => e.SavedAt)];
    public long TotalBytes => _saved.Values.Sum(e => e.Bytes);
    public bool IsSaved(string itemId) => _saved.ContainsKey(itemId);
    public bool IsSaving(string itemId) => _saving.Contains(itemId);

    public static bool CanRead(LibraryItem item) => item.Media.EbookKind is { } kind && ReadableFormats.Contains(kind);

    /// <summary>The copy on this PC, if there is one.</summary>
    public string? SavedFile(string itemId) =>
        _saved.TryGetValue(itemId, out var entry) && File.Exists(Path.Combine(Folder, entry.FileName))
            ? Path.Combine(Folder, entry.FileName)
            : null;

    /// <summary>
    /// The book's e-book on this PC, fetching it first if needed. A new file on the server (its ID
    /// changes) replaces the old copy.
    /// </summary>
    public async Task<string> FileAsync(LibraryItem item, CancellationToken ct = default)
    {
        if (item.Media.EbookKind is not { } format || !ReadableFormats.Contains(format))
            throw new InvalidOperationException("This book has no EPUB or PDF to read.");
        var prefix = DownloadManager.SafeName(item.Id) + "-";
        var name = prefix + DownloadManager.SafeName(item.Media.EbookFile?.Ino ?? "file") + "." + format;
        var local = Path.Combine(Folder, name);
        if (!File.Exists(local))
        {
            _saving.Add(item.Id);
            Changed?.Invoke();
            try
            {
                var bytes = await _api.DownloadFileAsync($"api/items/{item.Id}/ebook", local, ct: ct);
                foreach (var old in Directory.EnumerateFiles(Folder, prefix + "*").Where(f => !string.Equals(f, local, StringComparison.OrdinalIgnoreCase)))
                    TryDelete(old);
                Log.Info($"Saved the e-book of {item.Id} ({bytes / 1024} KB)");
            }
            finally
            {
                _saving.Remove(item.Id);
            }
        }
        _saved[item.Id] = new SavedEbook
        {
            ItemId = item.Id,
            Title = item.Title,
            Author = item.Author,
            Format = format,
            FileName = name,
            Bytes = new FileInfo(local).Length,
            SavedAt = _saved.GetValueOrDefault(item.Id)?.SavedAt ?? DateTimeOffset.UtcNow,
            HasAudio = item.Media.HasAudio,
        };
        Save();
        return local;
    }

    /// <summary>Takes the book off this PC.</summary>
    public void Remove(string itemId)
    {
        if (SavedFile(itemId) is { } file) TryDelete(file);
        if (_saved.Remove(itemId)) Save();
    }

    /// <summary>On sign-out: saved books belong to the account.</summary>
    public void RemoveAll()
    {
        try
        {
            if (Directory.Exists(Folder)) Directory.Delete(Folder, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Error("Couldn't delete saved e-books", e);
        }
        _saved = [];
        Changed?.Invoke();
    }

    private static void TryDelete(string file)
    {
        try { File.Delete(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error($"Couldn't delete {file}", e); }
    }

    private static Dictionary<string, SavedEbook> Load(string file)
    {
        try
        {
            if (File.Exists(file))
                return JsonSerializer.Deserialize<Dictionary<string, SavedEbook>>(File.ReadAllText(file), Json.Options) ?? [];
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            Log.Error("Couldn't read the saved e-books list", e);
        }
        return [];
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(_manifest, JsonSerializer.Serialize(_saved, Json.Options));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Error("Couldn't save the saved e-books list", e);
        }
        Changed?.Invoke();
    }
}
