using System.Text.Json;
using ExLibris.Core.Api;
using ExLibris.Core.Diagnostics;
using ExLibris.Core.Net;

namespace ExLibris.Core.Downloads;

public sealed class EbookPosition
{
    public string Location { get; set; } = "";
    public double Progress { get; set; }
    public double UpdatedAt { get; set; }
    public bool Pending { get; set; }
    public string? Base { get; set; }
}

public sealed class EbookPositions(string file, string locationsFolder)
{
    private string _file = file;
    private string _locationsFolder = locationsFolder;
    private Dictionary<string, EbookPosition> _positions = Load(file);

    /// <summary>Switches to another account's saved places.</summary>
    public void Open(string file, string locationsFolder)
    {
        _file = file;
        _locationsFolder = locationsFolder;
        _positions = Load(file);
    }
    private bool _flushing;

    public EbookPosition? Position(string itemId) => _positions.GetValueOrDefault(itemId);
    public bool HasPending => _positions.Values.Any(p => p.Pending);

    public (string Location, double Progress)? StartPosition(MediaProgress? server, string itemId)
    {
        var local = Position(itemId);
        if (server?.EbookLocation is { } location && ServerMovedOn(server, local)) return (location, server.EbookProgress ?? 0);
        return local is null ? null : (local.Location, local.Progress);
    }

    public static bool ServerMovedOn(MediaProgress? server, EbookPosition? local)
    {
        if (server?.EbookLocation is not { Length: > 0 } location) return false;
        if (local is null) return true;
        if (location == local.Location) return false;
        if (local.Base is { } baseLocation && location == baseLocation) return false;
        return (server.LastUpdate ?? 0) > local.UpdatedAt;
    }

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
                    position.Pending = false;
                    continue;
                }
                try
                {
                    await send(itemId, position);
                    sent = true;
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
            Directory.CreateDirectory(_locationsFolder);
            File.WriteAllText(LocationsFile(itemId), json);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Error("Couldn't keep the book's page map", e);
        }
    }

    private string LocationsFile(string itemId) => Path.Combine(_locationsFolder, DownloadManager.SafeName(itemId) + ".json");

    public void RemoveAll()
    {
        _positions = [];
        Persist();
        try { if (Directory.Exists(_locationsFolder)) Directory.Delete(_locationsFolder, recursive: true); }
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
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllText(_file, JsonSerializer.Serialize(_positions, Json.Options));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Error("Couldn't save your place in the e-book", e);
        }
    }
}
