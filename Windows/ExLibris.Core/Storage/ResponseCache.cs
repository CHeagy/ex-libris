using System.Security.Cryptography;
using System.Text;

namespace ExLibris.Core.Storage;

/// <summary>
/// The last copy of each server answer the app has read (libraries, Home, book pages...), kept on
/// disk so there's something to show without a connection. Cleared on sign-out. Answers that carry
/// tokens (the account) are never stored here.
/// </summary>
public sealed class ResponseCache
{
    private readonly string _folder;

    public ResponseCache(string? folder = null)
    {
        _folder = folder ?? AppPaths.ResponseCacheFolder;
    }

    public byte[]? Data(string key)
    {
        try { return File.ReadAllBytes(FileFor(key)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    public void Store(byte[] data, string key)
    {
        try
        {
            Directory.CreateDirectory(_folder);
            var file = FileFor(key);
            var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllBytes(temp, data);
            File.Move(temp, file, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Diagnostics.Log.Error("Couldn't save a copy of a server answer", e);
        }
    }

    public void RemoveAll()
    {
        try { if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Diagnostics.Log.Error("Couldn't clear saved server answers", e);
        }
    }

    /// <summary>
    /// One file per server and request: the server's whole address (two servers on one host, under
    /// different paths, stay apart), the path and the sorted query.
    /// </summary>
    public static string Key(Uri? server, string path, IReadOnlyDictionary<string, string>? query)
    {
        var q = string.Join("&", (query ?? new Dictionary<string, string>())
            .OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => $"{p.Key}={p.Value}"));
        var serverText = (server?.AbsoluteUri ?? "").TrimEnd('/');
        return $"{serverText}/{path}?{q}";
    }

    private string FileFor(string key)
    {
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
        return Path.Combine(_folder, hash + ".json");
    }
}
