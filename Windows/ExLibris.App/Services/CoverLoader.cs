using System.Runtime.InteropServices.WindowsRuntime;
using ExLibris.Core.Api;
using ExLibris.Core.Diagnostics;
using ExLibris.Core.Storage;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace ExLibris.App.Services;

/// <summary>A cover ready to show: the picture, and for covers that aren't square, a soft backdrop.</summary>
public sealed class CoverArt(BitmapImage image, BitmapImage? backdrop)
{
    public BitmapImage Image { get; } = image;
    /// <summary>A tiny copy of the cover, stretched behind a cover that isn't square. Null for square covers.</summary>
    public BitmapImage? Backdrop { get; } = backdrop;
    public bool IsSquare => Backdrop is null;
}

/// <summary>
/// Loads covers (which need the sign-in token, so a plain image address won't do), keeping them on
/// disk under %LOCALAPPDATA%\ExLibris\Cache\covers and the most recent few hundred in memory.
/// Mirrors ExLibris/API/ImageCache.swift. Used from the UI thread.
/// </summary>
public static class CoverLoader
{
    private const int MemoryLimit = 400;
    private static readonly Dictionary<string, LinkedListNode<(string Id, CoverArt Art)>> Memory = [];
    private static readonly LinkedList<(string Id, CoverArt Art)> Recent = new();
    private static readonly Dictionary<string, Task<CoverArt?>> InFlight = [];
    /// <summary>Books known to have no cover, so they aren't asked for again this session.</summary>
    private static readonly HashSet<string> Missing = [];
    /// <summary>A few at a time, so a page of covers doesn't open dozens of connections.</summary>
    private static readonly SemaphoreSlim Downloads = new(6);

    public static CoverArt? Cached(string itemId)
    {
        if (!Memory.TryGetValue(itemId, out var node)) return null;
        Recent.Remove(node);
        Recent.AddFirst(node);
        return node.Value.Art;
    }

    public static Task<CoverArt?> GetAsync(string itemId) =>
        Get(itemId, () => AppServices.Api.CoverAsync(itemId), backdrop: true);

    /// <summary>Key in the caches for an author's photo.</summary>
    public static string AuthorKey(string authorId) => "author-" + authorId;

    /// <summary>An author's photo (always filled to a circle, so no backdrop is made).</summary>
    public static Task<CoverArt?> GetAuthorAsync(string authorId) =>
        Get(AuthorKey(authorId), () => AppServices.Api.AuthorImageAsync(authorId), backdrop: false);

    private static Task<CoverArt?> Get(string key, Func<Task<byte[]?>> fetch, bool backdrop)
    {
        if (Cached(key) is { } art) return Task.FromResult<CoverArt?>(art);
        if (Missing.Contains(key)) return Task.FromResult<CoverArt?>(null);
        if (InFlight.TryGetValue(key, out var running)) return running;
        var task = LoadAsync(key, fetch, backdrop);
        InFlight[key] = task;
        return task;
    }

    /// <summary>Raised (on the UI thread) when a book's cover changed on the server and the new one is ready.</summary>
    public static event Action<string>? Changed;

    /// <summary>
    /// A book was edited on the server: if its cover has been loaded, fetch it again, and if it's
    /// different, use the new one everywhere it shows.
    /// </summary>
    public static async Task RefreshAsync(string itemId)
    {
        var file = FileFor(itemId);
        if (!Memory.ContainsKey(itemId) && !File.Exists(file)) return;
        try
        {
            var bytes = await AppServices.Api.CoverAsync(itemId);
            if (bytes is null) return;
            var old = await Task.Run(() => File.Exists(file) ? File.ReadAllBytes(file) : null);
            if (old is not null && old.AsSpan().SequenceEqual(bytes)) return;
            await Task.Run(() =>
            {
                Directory.CreateDirectory(AppPaths.CoverCacheFolder);
                File.WriteAllBytes(file, bytes);
            });
            var kept = AppServices.Downloads.CoverFile(itemId);
            if (File.Exists(kept)) await Task.Run(() => File.WriteAllBytes(kept, bytes));
            if (Memory.TryGetValue(itemId, out var node))
            {
                Recent.Remove(node);
                Memory.Remove(itemId);
            }
            Missing.Remove(itemId);
            await GetAsync(itemId);
            Log.Info($"New cover for {itemId}");
            Changed?.Invoke(itemId);
        }
        catch (Exception e) when (e is HttpRequestException or TimeoutException or IOException or ApiException)
        {
            Log.Info($"Couldn't refresh the cover of {itemId} ({e.Message})");
        }
    }

    /// <summary>Forgets every saved cover (on sign-out).</summary>
    public static void Clear()
    {
        Memory.Clear();
        Recent.Clear();
        Missing.Clear();
        try { if (Directory.Exists(AppPaths.CoverCacheFolder)) Directory.Delete(AppPaths.CoverCacheFolder, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("Couldn't clear saved covers", e); }
    }

    /// <summary>The saved cover file, if there is one (for the Windows media controls).</summary>
    public static string? SavedFile(string itemId) => File.Exists(FileFor(itemId)) ? FileFor(itemId) : null;

    private static string FileFor(string itemId) =>
        Path.Combine(AppPaths.CoverCacheFolder, string.Concat(itemId.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_')) + ".jpg");

    private static async Task<CoverArt?> LoadAsync(string itemId, Func<Task<byte[]?>> fetch, bool backdrop)
    {
        try
        {
            var file = FileFor(itemId);
            // The copy kept with a download stays after the cover cache is cleared (on sign-out).
            var kept = AppServices.Downloads.CoverFile(itemId);
            var bytes = await Task.Run(() => File.Exists(file) ? File.ReadAllBytes(file) : File.Exists(kept) ? File.ReadAllBytes(kept) : null);
            if (bytes is null)
            {
                await Downloads.WaitAsync();
                try { bytes = await fetch(); }
                finally { Downloads.Release(); }
                if (bytes is null)
                {
                    Missing.Add(itemId);
                    return null;
                }
                var data = bytes;
                _ = Task.Run(() =>
                {
                    try
                    {
                        Directory.CreateDirectory(AppPaths.CoverCacheFolder);
                        File.WriteAllBytes(file, data);
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                });
            }

            var backdropBytes = backdrop ? await Task.Run(() => MakeBackdropAsync(bytes)) : null;
            var art = new CoverArt(await ToBitmapAsync(bytes), backdropBytes is null ? null : await ToBitmapAsync(backdropBytes));
            Remember(itemId, art);
            return art;
        }
        catch (Exception e)
        {
            // Offline, or a picture Windows can't read: show the placeholder, try again next time.
            if (e is not HttpRequestException and not TimeoutException) Log.Error($"Couldn't load the cover of {itemId}", e);
            return null;
        }
        finally
        {
            InFlight.Remove(itemId);
        }
    }

    private static void Remember(string itemId, CoverArt art)
    {
        if (Memory.TryGetValue(itemId, out var old)) Recent.Remove(old);
        Memory[itemId] = Recent.AddFirst((itemId, art));
        while (Recent.Count > MemoryLimit)
        {
            Memory.Remove(Recent.Last!.Value.Id);
            Recent.RemoveLast();
        }
    }

    private static async Task<BitmapImage> ToBitmapAsync(byte[] bytes)
    {
        using var stream = new InMemoryRandomAccessStream();
        await stream.WriteAsync(bytes.AsBuffer());
        stream.Seek(0);
        var image = new BitmapImage();
        await image.SetSourceAsync(stream);
        return image;
    }

    /// <summary>
    /// For a cover that isn't square: an 8-pixel-wide copy, which stretched up becomes a soft wash
    /// of the cover's own colours. Null for square covers (within 4%).
    /// </summary>
    private static async Task<byte[]?> MakeBackdropAsync(byte[] bytes)
    {
        using var input = new InMemoryRandomAccessStream();
        await input.WriteAsync(bytes.AsBuffer());
        input.Seek(0);
        var decoder = await BitmapDecoder.CreateAsync(input);
        double w = decoder.PixelWidth, h = decoder.PixelHeight;
        if (w <= 0 || h <= 0 || Math.Abs(w / h - 1) < 0.04) return null;

        const uint tinyWidth = 8;
        var tinyHeight = (uint)Math.Max(1, Math.Round(tinyWidth * h / w));
        var transform = new BitmapTransform
        {
            ScaledWidth = tinyWidth, ScaledHeight = tinyHeight, InterpolationMode = BitmapInterpolationMode.Fant,
        };
        // The server re-encodes covers, so there's no rotation flag to respect.
        var pixels = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, transform,
            ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.ColorManageToSRgb);

        using var output = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, output);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, tinyWidth, tinyHeight, 96, 96,
                             pixels.DetachPixelData());
        await encoder.FlushAsync();
        var result = new byte[output.Size];
        output.Seek(0);
        await output.ReadAsync(result.AsBuffer(), (uint)output.Size, InputStreamOptions.None);
        return result;
    }
}
