using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using ExLibris.Core.Diagnostics;

namespace ExLibris.Core.Updates;

/// <summary>A problem with an update, in plain words.</summary>
public sealed class UpdateException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Asks the update server whether there's a newer version, and downloads it. Has its own
/// connection, separate from the Audiobookshelf one, so the server's sign-in never goes to the
/// update server. Only https:// addresses are used (plain http:// only on this PC, for testing),
/// and only updates signed by the release key are offered.
/// </summary>
public sealed class UpdateChecker
{
    private readonly HttpClient _http;
    private readonly string _publicKey;

    public Uri Feed { get; }
    public Version Current { get; }
    /// <summary>This copy's platform; updates for any other are refused.</summary>
    public string Platform { get; }

    public UpdateChecker(Uri feed, string publicKey, Version current, string platform, HttpMessageHandler? handler = null)
    {
        Feed = Checked(feed);
        Platform = platform;
        _publicKey = publicKey;
        Current = current;
        _http = handler is null ? new HttpClient() : new HttpClient(handler);
        _http.Timeout = Timeout.InfiniteTimeSpan; // each call sets its own
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("ExLibris-Windows", current.ToString(3)));
    }

    private static Uri Checked(Uri url) =>
        url.Scheme == Uri.UriSchemeHttps || url.Scheme == Uri.UriSchemeHttp && url.IsLoopback ? url
            : throw new UpdateException($"Updates must come from an https:// address, not {url.Scheme}://.");

    /// <summary>The newer version on offer, or null when this is the latest.</summary>
    public async Task<UpdateManifest?> CheckAsync(CancellationToken ct = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(30));
        byte[] body;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, Feed);
            request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true };
            using var response = await _http.SendAsync(request, cts.Token);
            if (response.StatusCode == HttpStatusCode.NotFound) throw new UpdateException("The update server has no update information yet.");
            if (!response.IsSuccessStatusCode) throw new UpdateException($"The update server answered with an error ({(int)response.StatusCode}).");
            body = await response.Content.ReadAsByteArrayAsync(cts.Token);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new UpdateException("Couldn't reach the update server.", e);
        }

        UpdateManifest manifest;
        try
        {
            manifest = UpdateManifest.FromJson(body);
        }
        catch (JsonException e)
        {
            throw new UpdateException("The update server's information couldn't be read.", e);
        }
        if (!manifest.HasValidSignature(_publicKey))
            throw new UpdateException("The update information isn't signed by Ex Libris, so it was ignored.");
        if (manifest.Platform != Platform)
            throw new UpdateException($"The update server offered an update for {manifest.Platform}, not this PC ({Platform}), so it was ignored.");
        if (UpdateManifest.ParseVersion(manifest.Version) is not { } offered)
            throw new UpdateException("The update information has no version number.");
        return offered > Current ? manifest : null;
    }

    /// <summary>The zip's full address.</summary>
    public Uri ZipUrl(UpdateManifest manifest) => Checked(new Uri(Feed, manifest.Url));

    /// <summary>
    /// Downloads the update's file (the installer) into <paramref name="folder"/> and checks it is
    /// exactly the signed one (size and SHA-256). Returns its path. <paramref name="progress"/> gets 0 to 1.
    /// </summary>
    public async Task<string> DownloadAsync(UpdateManifest manifest, string folder, IProgress<double>? progress = null,
                                            CancellationToken ct = default)
    {
        Directory.CreateDirectory(folder);
        var name = Path.GetFileName(ZipUrl(manifest).LocalPath);
        if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || !(name.EndsWith(".exe") || name.EndsWith(".zip")))
            throw new UpdateException("The update's file name isn't one Ex Libris uses.");
        var file = Path.Combine(folder, name);
        var part = file + ".part";
        try
        {
            using var response = await _http.GetAsync(ZipUrl(manifest), HttpCompletionOption.ResponseHeadersRead, ct);
            if (!response.IsSuccessStatusCode) throw new UpdateException($"The update server answered with an error ({(int)response.StatusCode}).");
            using var sha = SHA256.Create();
            long done = 0;
            await using (var input = await response.Content.ReadAsStreamAsync(ct))
            await using (var output = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true))
            {
                var buffer = new byte[1 << 16];
                while (true)
                {
                    using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    stall.CancelAfter(TimeSpan.FromSeconds(60));
                    var read = await input.ReadAsync(buffer, stall.Token);
                    if (read == 0) break;
                    done += read;
                    if (done > manifest.Size) throw new UpdateException("The download is bigger than the update should be.");
                    sha.TransformBlock(buffer, 0, read, null, 0);
                    await output.WriteAsync(buffer.AsMemory(0, read), ct);
                    progress?.Report(manifest.Size > 0 ? (double)done / manifest.Size : 0);
                }
            }
            sha.TransformFinalBlock([], 0, 0);
            if (done != manifest.Size) throw new UpdateException("The download was cut short. Try again.");
            if (!Convert.ToHexString(sha.Hash!).Equals(manifest.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new UpdateException("The download doesn't match the signed update, so it wasn't used.");
            File.Move(part, file, overwrite: true);
            Log.Info($"Downloaded update {manifest.Version} ({done / 1024 / 1024} MB), checked");
            return file;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new UpdateException("The update couldn't be downloaded.", e);
        }
        finally
        {
            try { File.Delete(part); } catch (IOException) { }
        }
    }
}
