using System.Text.Json;
using ExLibris.Core.Api;
using ExLibris.Core.Diagnostics;
using ExLibris.Core.Net;

namespace ExLibris.Core.Downloads;

/// <summary>Your place in a book's e-book, saved on this PC.</summary>
public sealed class EbookPosition
{
    /// <summary>An EPUB CFI, or a PDF page number.</summary>
    public string Location { get; set; } = "";
    public double Progress { get; set; }
    /// <summary>Milliseconds since 1970, like the server's lastUpdate.</summary>
    public double UpdatedAt { get; set; }
    public bool Pending { get; set; }
    /// <summary>
    /// The server's place when this one was saved. If the server still has it, nobody has read on
    /// elsewhere, even if its timestamp is newer (listening to the audio moves that too).
    /// </summary>
    public string? Base { get; set; }
}

/// <summary>
/// Your place in each e-book (ebook-positions.json), saved at once and sent to the server shortly
/// after, or once it's back, in the same form as the Audiobookshelf web reader so either can pick
/// up where the other left off. Also keeps epub.js's page maps. Mirrors the positions part of
/// ExLibris/Reader/EbookStore.swift. Used from one thread.
/// </summary>
public sealed class EbookPositions(string file, string locationsFolder)
{
    private Dictionary<string, EbookPosition> _positions = Load(file);
    private bool _flushing;

    public EbookPosition? Position(string itemId) => _positions.GetValueOrDefault(itemId);
    public bool HasPending => _positions.Values.Any(p => p.Pending);

    /// <summary>Where to open the book: the newer of the server's place and this PC's.</summary>
    public (string Location, double Progress)? StartPosition(MediaProgress? server, string itemId)
    {
        var local = Position(itemId);
        if (server?.EbookLocation is { } location && ServerMovedOn(server, local)) return (location, server.EbookProgress ?? 0);
        return local is null ? null : (local.Location, local.Progress);
    }

    /// <summary>Whether the server has a place in the book set on another device after this one's.</summary>
    public static bool ServerMovedOn(MediaProgress? server, EbookPosition? local)
    {
        if (server?.EbookLocation is not { Length: > 0 } location) return false;
        if (local is null) return true;
        if (location == local.Location) return false;
        if (local.Base is { } baseLocation && location == baseLocation) return false;
        return (server.LastUpdate ?? 0) > local.UpdatedAt;
    }

    /// <summary>Saves your place on this PC (the caller sends it a moment later with <see cref="FlushPendingAsync"/>).</summary>
    public void Save(string itemId, string location, double progress, MediaProgress? server)
    {
        var previous = Position(itemId);
        var baseLocation = previous?.Pending == true ? previous.Base : server?.EbookLocation;
        _positions[itemId] = new EbookPosition
        {
            Location = location,
            Progress = Math.Clamp(progress, 0, 1),
            UpdatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            Pending = true,
            Base = baseLocation,
        };
        Persist();
    }

    /// <summary>
    /// Sends places not yet on the server, unless it has a newer one from another device. Stops when
    /// the server can't be reached; drops one the server refuses (a deleted book, say).
    /// </summary>
    public async Task<bool> FlushPendingAsync(Func<string, MediaProgress?> serverProgress, Func<string, EbookPosition, Task> send)
    {
        if (_flushing || !HasPending) return false;
        _flushing = true;
        var sent = false;
        try
        {
            foreach (var (itemId, position) in _positions.Where(p => p.Value.Pending).ToList())
            {
                if (ServerMovedOn(serverProgress(itemId), position))
                {
                    position.Pending = false; // read on another device since
                    continue;
                }
                try
                {
                    await send(itemId, position);
                    sent = true;
                    // Only clear it if no newer page turn arrived while this was sending.
                    if (ReferenceEquals(Position(itemId), position)) position.Pending = false;
                }
                catch (Exception e) when (Connectivity.IsConnectivityError(e) || e is ApiException { Kind: ApiErrorKind.Unauthorized })
                {
                    break;
                }
                catch (Exception e)
                {
                    Log.Error($"Your place in {itemId} wasn't accepted", e);
                    position.Pending = false;
                }
            }
        }
        finally
        {
            _flushing = false;
            Persist();
        }
        return sent;
    }

    // ---- epub.js page maps ----

    public string? Locations(string itemId)
    {
        var path = LocationsFile(itemId);
        try { return File.Exists(path) ? File.ReadAllText(path) : null; }
        catch (IOException) { return null; }
    }

    public void SaveLocations(string itemId, string json)
    {
        try
        {
            Directory.CreateDirectory(locationsFolder);
            File.WriteAllText(LocationsFile(itemId), json);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Error("Couldn't keep the book's page map", e);
        }
    }

    private string LocationsFile(string itemId) => Path.Combine(locationsFolder, DownloadManager.SafeName(itemId) + ".json");

    /// <summary>On sign-out: places belong to the account.</summary>
    public void RemoveAll()
    {
        _positions = [];
        Persist();
        try { if (Directory.Exists(locationsFolder)) Directory.Delete(locationsFolder, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("Couldn't clear page maps", e); }
    }

    private static Dictionary<string, EbookPosition> Load(string file)
    {
        try
        {
            if (File.Exists(file))
                return JsonSerializer.Deserialize<Dictionary<string, EbookPosition>>(File.ReadAllText(file), Json.Options) ?? [];
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            Log.Error("Couldn't read saved e-book places", e);
        }
        return [];
    }

    private void Persist()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, JsonSerializer.Serialize(_positions, Json.Options));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Error("Couldn't save your place in the e-book", e);
        }
    }
}
