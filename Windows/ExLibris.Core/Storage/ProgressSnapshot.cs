using System.Text.Json;
using ExLibris.Core.Api;

namespace ExLibris.Core.Storage;

/// <summary>
/// The last positions the server reported, kept on this PC so that starting without a connection
/// still knows where each book was left, instead of beginning again (and later sending that up).
/// It lives with the saved server answers, so signing out removes it.
/// </summary>
public static class ProgressSnapshot
{
    private const string Path = "exlibris/progress-snapshot";

    public static string Key(Uri? server) => ResponseCache.Key(server, Path, null);

    public static void Save(ResponseCache cache, Uri? server, IEnumerable<MediaProgress> progress)
    {
        if (server is null) return;
        cache.Store(JsonSerializer.SerializeToUtf8Bytes(progress.ToList(), Json.Options), Key(server));
    }

    public static List<MediaProgress> Load(ResponseCache cache, Uri? server)
    {
        if (server is null || cache.Data(Key(server)) is not { } data) return [];
        try { return JsonSerializer.Deserialize<List<MediaProgress>>(data, Json.Options) ?? []; }
        catch (JsonException) { return []; }
    }
}
