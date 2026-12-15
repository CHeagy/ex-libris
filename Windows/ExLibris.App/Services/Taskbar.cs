using System.ComponentModel;
using System.Runtime.InteropServices;
using ExLibris.Core.Diagnostics;
using ExLibris.Core.Storage;
using Microsoft.UI.Xaml;
using Microsoft.Win32;
using static ExLibris.App.Helpers.ShellInterop;

namespace ExLibris.App.Services;

/// <summary>
/// Back, play/pause and forward buttons on the taskbar preview, and a jump list of books to continue,
/// which opens Ex Libris with --listen so a click starts that book.
/// </summary>
public static class Taskbar
{
    private const uint BackId = 1, PlayId = 2, ForwardId = 3;
    private const int JumpListSize = 5;
    private const string JumpListCategory = "Continue Listening";

    private static IntPtr _hwnd;
    private static uint _buttonCreatedMessage;
    private static SubclassProc? _proc;
    private static ITaskbarList3? _taskbar;
    private static bool _buttonsAdded;
    private static readonly Dictionary<string, IntPtr> Icons = [];
    private static RecentlyPlayed? _recent;

    private static Player Player => AppServices.Player;

    private static RecentlyPlayed Recent =>
        _recent ??= RecentlyPlayed.FromJson(AppServices.Settings.GetString(SettingKeys.RecentlyPlayed));

    public static void Attach(Window window)
    {
        try
        {
            _hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
            _buttonCreatedMessage = RegisterWindowMessage("TaskbarButtonCreated");
            _proc = WindowProc;
            SetWindowSubclass(_hwnd, _proc, 1, 0);
        }
        catch (Exception e)
        {
            Log.Error("Couldn't watch the window for the taskbar", e);
        }
        Player.PropertyChanged += OnPlayerChanged;
        AppServices.State.PropertyChanged += OnStateChanged;
    }

    private static IntPtr WindowProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam, UIntPtr id, UIntPtr data)
    {
        if (message == _buttonCreatedMessage && _buttonCreatedMessage != 0)
        {
            AddButtons();
        }
        else if (message == WM_COMMAND && (wParam.ToInt64() >> 16 & 0xFFFF) == THBN_CLICKED)
        {
            OnButton((uint)(wParam.ToInt64() & 0xFFFF));
            return IntPtr.Zero;
        }
        else if (message == WM_SETTINGCHANGE && lParam != IntPtr.Zero && Marshal.PtrToStringUni(lParam) == "ImmersiveColorSet"
                 || message == WM_DPICHANGED)
        {
            ClearIcons();
            UpdateButtons();
        }
        return DefSubclassProc(hwnd, message, wParam, lParam);
    }

    private static void OnButton(uint id)
    {
        if (!Player.HasItem) return;
        switch (id)
        {
            case BackId: Player.SkipBack(); break;
            case PlayId: Player.TogglePlayPause(); break;
            case ForwardId: Player.SkipForward(); break;
        }
    }

    private static void AddButtons()
    {
        try
        {
            // Explorer sends this again when it restarts, with a fresh taskbar.
            _taskbar = (ITaskbarList3)new TaskbarList();
            _taskbar.HrInit();
            var hr = _taskbar.ThumbBarAddButtons(_hwnd, 3, Buttons());
            _buttonsAdded = hr >= 0;
            Log.Info(_buttonsAdded ? "Taskbar buttons added" : $"Taskbar buttons weren't added: 0x{hr:X8}");
        }
        catch (Exception e)
        {
            Log.Error("Couldn't add the taskbar buttons", e);
        }
    }

    private static void UpdateButtons()
    {
        if (_taskbar is null || !_buttonsAdded) return;
        try
        {
            var hr = _taskbar.ThumbBarUpdateButtons(_hwnd, 3, Buttons());
            if (hr < 0) Log.Info($"Taskbar buttons weren't updated: 0x{hr:X8}");
        }
        catch (Exception e)
        {
            Log.Error("Couldn't update the taskbar buttons", e);
        }
    }

    private static ThumbButton[] Buttons()
    {
        var flags = Player.HasItem ? ThumbFlags.Enabled : ThumbFlags.Hidden;
        var playing = Player.IsPlaying;
        return
        [
            Button(BackId, "back", $"Back {(int)Player.SkipBackSeconds} seconds", flags),
            Button(PlayId, playing ? "pause" : "play", playing ? "Pause" : "Play", flags),
            Button(ForwardId, "forward", $"Forward {(int)Player.SkipForwardSeconds} seconds", flags),
        ];
    }

    private static ThumbButton Button(uint id, string glyph, string tip, ThumbFlags flags) => new()
    {
        Mask = ThumbMask.Icon | ThumbMask.Tooltip | ThumbMask.Flags,
        Id = id,
        Icon = Icon(glyph),
        Tip = tip,
        Flags = flags,
    };

    private static void OnPlayerChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(Player.Current):
                // Test runs (--no-progress) leave the listener's history alone.
                if (Player.Current is { } now && !Helpers.TestHooks.Has("--no-progress") && Recent.Add(new RecentEntry(now.ItemId, now.EpisodeId, now.Title)))
                {
                    SaveRecent();
                    RefreshJumpList();
                }
                UpdateButtons();
                break;
            case nameof(Player.IsPlaying):
                UpdateButtons();
                break;
        }
    }

    private static void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(AppState.IsSignedIn) || AppServices.State.IsSignedIn) return;
        Recent.Clear();
        SaveRecent();
        RefreshJumpList();
    }

    private static void SaveRecent() => AppServices.Settings.Set(SettingKeys.RecentlyPlayed, Recent.ToJson());

    /// <summary>Rebuilds the jump list from the books played lately that aren't finished.</summary>
    public static void RefreshJumpList()
    {
        ICustomDestinationList? list = null;
        try
        {
            list = (ICustomDestinationList)new DestinationList();
            var iid = IID_IObjectArray;
            var removed = (IObjectArray)list.BeginList(out _, ref iid);
            if (ForgetRemoved(removed)) SaveRecent();

            var exe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "ExLibris.exe");
            var state = AppServices.State;
            var entries = state.IsSignedIn
                ? Recent.Entries.Where(e => state.Progress(e.ItemId, e.EpisodeId)?.IsFinished != true).Take(JumpListSize).ToList()
                : [];
            var shown = "nothing";
            if (entries.Count > 0)
            {
                var items = (IObjectCollection)new EnumerableObjectCollection();
                foreach (var entry in entries) items.AddObject(Link(exe, entry.Title, $"Play {entry.Title}",
                                                                     LaunchAction.PlayArguments(entry.ItemId, entry.EpisodeId)));
                var hr = list.AppendCategory(JumpListCategory, items);
                shown = $"{entries.Count} books";
                if (hr < 0)
                {
                    // Refused when "Show recently opened items in Jump Lists" is off in Windows settings.
                    // Respect that: offer Resume, without naming the book.
                    var tasks = (IObjectCollection)new EnumerableObjectCollection();
                    tasks.AddObject(Link(exe, "Resume Listening", "Carry on with the book you were listening to", ["--resume"]));
                    hr = list.AddUserTasks(tasks);
                    shown = hr < 0 ? $"nothing (0x{hr:X8})" : "Resume Listening only, as recent items are turned off";
                }
            }
            list.CommitList();
            Log.Info($"Jump list: {shown}");
        }
        catch (Exception e)
        {
            Log.Error("Couldn't update the jump list", e);
            try { list?.AbortList(); } catch (Exception) { }
        }
    }

    /// <summary>Books someone removed from the jump list mustn't be added again.</summary>
    private static bool ForgetRemoved(IObjectArray removed)
    {
        var changed = false;
        var iid = IID_IShellLinkW;
        for (uint i = 0; i < removed.GetCount(); i++)
        {
            if (removed.GetAt(i, ref iid) is not IShellLinkW link) continue;
            var args = new System.Text.StringBuilder(1024);
            link.GetArguments(args, args.Capacity);
            if (LaunchAction.Parse(SplitCommandLine(args.ToString())) is LaunchAction.Play play)
                changed |= Recent.Remove(play.ItemId, play.EpisodeId);
        }
        return changed;
    }

    private static IShellLinkW Link(string exe, string title, string tooltip, IEnumerable<string> args)
    {
        var link = (IShellLinkW)new ShellLink();
        link.SetPath(exe);
        link.SetArguments(LaunchAction.Join(args));
        link.SetIconLocation(exe, 0);
        link.SetDescription(tooltip);
        var store = (IPropertyStore)link;
        var key = TitleKey;
        var value = new PropVariant { Type = 31 /* VT_LPWSTR */, Pointer = Marshal.StringToCoTaskMemUni(title) };
        try
        {
            store.SetValue(ref key, ref value);
            store.Commit();
        }
        finally
        {
            Marshal.FreeCoTaskMem(value.Pointer);
        }
        return link;
    }

    /// <summary>Does what a jump list click, or opening the app again with --listen or --resume, asks for.</summary>
    public static void Run(LaunchAction? action)
    {
        if (action is null || !AppServices.State.IsSignedIn) return;
        switch (action)
        {
            case LaunchAction.Play play:
                Log.Info($"Taskbar: play {play.ItemId}");
                _ = Player.PlayAsync(play.ItemId, play.EpisodeId);
                break;
            case LaunchAction.Resume when Player.HasItem:
                Player.Resume();
                break;
            case LaunchAction.Resume:
                var next = Recent.Entries.FirstOrDefault(e =>
                    AppServices.State.Progress(e.ItemId, e.EpisodeId)?.IsFinished != true);
                if (next is not null) _ = Player.PlayAsync(next.ItemId, next.EpisodeId);
                break;
        }
    }

    public static string[] SplitCommandLine(string? commandLine)
    {
        if (string.IsNullOrWhiteSpace(commandLine)) return [];
        var argv = CommandLineToArgvW(commandLine, out var count);
        if (argv == IntPtr.Zero) return [];
        try
        {
            var args = new string[count];
            for (var i = 0; i < count; i++) args[i] = Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv, i * IntPtr.Size)) ?? "";
            return args;
        }
        finally
        {
            LocalFree(argv);
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CommandLineToArgvW(string commandLine, out int count);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);

    // The button pictures are drawn here, in the taskbar's colour, so they suit light and dark mode.

    private static void ClearIcons()
    {
        foreach (var icon in Icons.Values) DestroyIcon(icon);
        Icons.Clear();
    }

    private static IntPtr Icon(string glyph)
    {
        if (Icons.TryGetValue(glyph, out var cached)) return cached;
        var dpi = _hwnd == IntPtr.Zero ? 96 : (int)GetDpiForWindow(_hwnd);
        var size = Math.Max(16, (int)Math.Round(16 * (dpi <= 0 ? 96 : dpi) / 96.0));
        var icon = IconFromPixels(Draw(glyph, size, TaskbarIsLight() ? (byte)0x1C : (byte)0xFF), size);
        Icons[glyph] = icon;
        return icon;
    }

    private static bool TaskbarIsLight()
    {
        try
        {
            return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                                     "SystemUsesLightTheme", 0) is int light && light == 1;
        }
        catch (Exception) { return false; }
    }

    private readonly record struct Tri(double Ax, double Ay, double Bx, double By, double Cx, double Cy)
    {
        public bool Contains(double x, double y)
        {
            double d1 = Side(x, y, Ax, Ay, Bx, By), d2 = Side(x, y, Bx, By, Cx, Cy), d3 = Side(x, y, Cx, Cy, Ax, Ay);
            return !((d1 < 0 || d2 < 0 || d3 < 0) && (d1 > 0 || d2 > 0 || d3 > 0));
        }

        private static double Side(double px, double py, double ax, double ay, double bx, double by) =>
            (px - bx) * (ay - by) - (ax - bx) * (py - by);
    }

    private static Func<double, double, bool> Shape(string glyph) => glyph switch
    {
        "play" => new Tri(0.24, 0.12, 0.24, 0.88, 0.88, 0.5).Contains,
        "pause" => (x, y) => y is >= 0.14 and <= 0.86 && (x is >= 0.2 and <= 0.42 || x is >= 0.58 and <= 0.8),
        "back" => (x, y) => new Tri(0.52, 0.2, 0.52, 0.8, 0.08, 0.5).Contains(x, y) || new Tri(0.94, 0.2, 0.94, 0.8, 0.5, 0.5).Contains(x, y),
        _ => (x, y) => new Tri(0.48, 0.2, 0.48, 0.8, 0.92, 0.5).Contains(x, y) || new Tri(0.06, 0.2, 0.06, 0.8, 0.5, 0.5).Contains(x, y),
    };

    /// <summary>BGRA pixels, smoothed by sampling each pixel 4×4 times.</summary>
    internal static byte[] Draw(string glyph, int size, byte shade)
    {
        const int Samples = 4;
        var inside = Shape(glyph);
        var pixels = new byte[size * size * 4];
        for (var py = 0; py < size; py++)
        for (var px = 0; px < size; px++)
        {
            var hits = 0;
            for (var sy = 0; sy < Samples; sy++)
            for (var sx = 0; sx < Samples; sx++)
                if (inside((px + (sx + 0.5) / Samples) / size, (py + (sy + 0.5) / Samples) / size)) hits++;
            var at = (py * size + px) * 4;
            pixels[at] = pixels[at + 1] = pixels[at + 2] = shade;
            pixels[at + 3] = (byte)(255 * hits / (Samples * Samples));
        }
        return pixels;
    }
}
