using System.Runtime.InteropServices.WindowsRuntime;
using ExLibris.Core.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace ExLibris.App.Helpers;

/// <summary>
/// Debug aid: "ExLibris.exe --snapshot=C:\path\shot.png" saves a picture of the window's contents
/// a few seconds after launch (and "--snapshot-delay=10" waits longer), so screens can be checked
/// without anyone looking. Only what the app itself draws is captured.
/// </summary>
public static class Snapshot
{
    // Held here so the garbage collector can't drop the timer before it fires.
    private static Microsoft.UI.Dispatching.DispatcherQueueTimer? _timer;

    public static void ScheduleFromCommandLine(Window window)
    {
        var args = Environment.GetCommandLineArgs();
        var path = args.FirstOrDefault(a => a.StartsWith("--snapshot=", StringComparison.Ordinal))?["--snapshot=".Length..];
        if (string.IsNullOrEmpty(path)) return;
        var delayArg = args.FirstOrDefault(a => a.StartsWith("--snapshot-delay=", StringComparison.Ordinal));
        var delay = delayArg is not null && int.TryParse(delayArg["--snapshot-delay=".Length..], out var s) ? s : 4;

        var timer = _timer = window.DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromSeconds(delay);
        timer.IsRepeating = false;
        timer.Tick += async (_, _) =>
        {
            Log.Info("Taking snapshot");
            try { await SaveAsync(window, path); Log.Info($"Snapshot saved to {path}"); }
            catch (Exception e) { Log.Error("Snapshot failed", e); }
        };
        timer.Start();
    }

    public static async Task SaveAsync(Window window, string path)
    {
        if (window.Content is not UIElement content) return;
        var bitmap = new RenderTargetBitmap();
        await bitmap.RenderAsync(content);
        var pixels = (await bitmap.GetPixelsAsync()).ToArray();
        // The Mica backdrop isn't part of the render: lay the picture over the theme's plain background.
        var dark = (content as FrameworkElement)?.ActualTheme == ElementTheme.Dark;
        var bg = dark ? (byte)0x20 : (byte)0xF3;
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var transparent = 255 - pixels[i + 3];
            for (var c = 0; c < 3; c++) pixels[i + c] = (byte)Math.Min(255, pixels[i + c] + bg * transparent / 255);
            pixels[i + 3] = 255;
        }
        using var stream = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        var scale = content.XamlRoot?.RasterizationScale ?? 1;
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
            (uint)bitmap.PixelWidth, (uint)bitmap.PixelHeight, 96 * scale, 96 * scale, pixels);
        await encoder.FlushAsync();
        stream.Seek(0);
        var bytes = new byte[stream.Size];
        await stream.ReadAsync(bytes.AsBuffer(), (uint)stream.Size, InputStreamOptions.None);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        await File.WriteAllBytesAsync(path, bytes);
    }
}
