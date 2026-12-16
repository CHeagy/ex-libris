using System.ComponentModel;
using System.Runtime.InteropServices;
using ExLibris.Core.Diagnostics;
using ExLibris.Core.Storage;

namespace ExLibris.App.Services;

/// <summary>
/// The Ex Libris icon in the notification area (by the clock), shown while the main window is closed but a book
/// keeps playing, or Ex Libris started with Windows and waits there. Selecting it (click, or Enter after Win+B) opens the window again; its menu (right-click, or
/// Shift+F10) has the playback controls and Quit. Built on Shell_NotifyIcon, which WinUI has no wrapper for.
/// </summary>
public static class TrayIcon
{
    private const string WindowClass = "ExLibrisNotificationArea";
    private const uint IconId = 1;
    private const uint CallbackMessage = WM_APP + 1;

    private enum Command : uint { PlayPause = 1, SkipBack, SkipForward, MiniPlayer, Open, Quit }

    private static IntPtr _window;
    private static IntPtr _icon;
    private static uint _taskbarCreated;
    private static bool _shown;
    private static bool _menuOpen;
    private static WndProc? _wndProc;   // kept so the delegate isn't collected while Windows still calls it

    private static Player Player => AppServices.Player;

    /// <param name="hint">Whether to explain, the first time, where Ex Libris went.</param>
    public static void Show(bool hint = true)
    {
        if (_shown) return;
        EnsureWindow();
        var data = NewData(NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP);
        data.szTip = Tip();
        if (!Shell_NotifyIcon(NIM_ADD, ref data))
        {
            Log.Info("Couldn't add the notification area icon");
            return;
        }
        data.uTimeoutOrVersion = NOTIFYICON_VERSION_4;
        Shell_NotifyIcon(NIM_SETVERSION, ref data);
        _shown = true;
        Player.PropertyChanged += OnPlayerChanged;
        Log.Info("Notification area icon shown");

        if (hint && !AppServices.Settings.GetBool(SettingKeys.NotificationAreaHintShown))
        {
            AppServices.Settings.Set(SettingKeys.NotificationAreaHintShown, true);
            var balloon = NewData(NIF_INFO);
            balloon.szInfoTitle = Player.IsPlaying ? "Ex Libris is still playing" : "Ex Libris is still running";
            balloon.szInfo = "Select its icon by the clock to open it again, or right-click the icon to quit.";
            balloon.dwInfoFlags = NIIF_NONE | NIIF_RESPECT_QUIET_TIME;
            Shell_NotifyIcon(NIM_MODIFY, ref balloon);
        }
    }

    public static void Hide()
    {
        if (!_shown) return;
        var data = NewData(0);
        Shell_NotifyIcon(NIM_DELETE, ref data);
        _shown = false;
        Player.PropertyChanged -= OnPlayerChanged;
        Log.Info("Notification area icon removed");
    }

    private static void OnPlayerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!_shown || e.PropertyName is not (nameof(Player.IsPlaying) or nameof(Player.Current))) return;
        var data = NewData(NIF_TIP | NIF_SHOWTIP);
        data.szTip = Tip();
        Shell_NotifyIcon(NIM_MODIFY, ref data);
    }

    private static string Tip()
    {
        var tip = !Player.HasItem ? "Ex Libris"
            : $"Ex Libris: {(Player.IsPlaying ? "playing" : "paused")}, {Player.Title}";
        return tip.Length > 127 ? tip[..126] + "…" : tip;
    }

    private static void EnsureWindow()
    {
        if (_window != IntPtr.Zero) return;
        _wndProc = OnMessage;
        var instance = GetModuleHandle(null);
        var windowClass = new WNDCLASSEX
        {
            cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
            hInstance = instance,
            lpszClassName = WindowClass,
        };
        RegisterClassEx(ref windowClass);
        // A hidden top-level window rather than a message-only one, so it hears "TaskbarCreated" when Explorer
        // restarts and can put the icon back.
        _window = CreateWindowEx(0, WindowClass, "Ex Libris", 0, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);
        _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
        _icon = LoadImage(IntPtr.Zero, Path.Combine(AppContext.BaseDirectory, "Assets", "ExLibris.ico"), IMAGE_ICON,
            GetSystemMetrics(SM_CXSMICON), GetSystemMetrics(SM_CYSMICON), LR_LOADFROMFILE);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Hide();
    }

    private static IntPtr OnMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (message == CallbackMessage)
            {
                switch ((uint)(lParam.ToInt64() & 0xFFFF))
                {
                    case NIN_SELECT or NIN_KEYSELECT:
                        App.BringToFront();
                        break;
                    case WM_CONTEXTMENU:
                        ShowMenu((short)(wParam.ToInt64() & 0xFFFF), (short)((wParam.ToInt64() >> 16) & 0xFFFF));
                        break;
                }
                return IntPtr.Zero;
            }
            if (message == WM_COMMAND)
            {
                Run((Command)(wParam.ToInt64() & 0xFFFF));
                return IntPtr.Zero;
            }
            if (message == _taskbarCreated && _shown)
            {
                _shown = false;
                Player.PropertyChanged -= OnPlayerChanged;
                Show();
            }
        }
        catch (Exception e)
        {
            Log.Error("Notification area icon failed", e);
        }
        return DefWindowProc(window, message, wParam, lParam);
    }

    private static void ShowMenu(int x, int y)
    {
        if (_menuOpen) return;   // a second right-click while the menu is up
        _menuOpen = true;
        var menu = CreatePopupMenu();
        try
        {
            var playing = Player.HasItem;
            if (playing)
            {
                var title = Player.Title.Length > 60 ? Player.Title[..59] + "…" : Player.Title;
                AppendMenu(menu, MF_STRING | MF_GRAYED, 0, title.Replace("&", "&&"));
                AppendMenu(menu, MF_SEPARATOR, 0, null);
            }
            var enabled = playing ? MF_STRING : MF_STRING | MF_GRAYED;
            if (playing) AppendMenu(menu, MF_STRING, (uint)Command.PlayPause, Player.IsPlaying ? "&Pause" : "&Play");
            else AppendMenu(menu, AppServices.State.IsSignedIn ? MF_STRING : MF_STRING | MF_GRAYED, (uint)Command.PlayPause, "&Resume Listening");
            AppendMenu(menu, enabled, (uint)Command.SkipBack, $"&Back {Player.SkipBackSeconds:0} seconds");
            AppendMenu(menu, enabled, (uint)Command.SkipForward, $"&Forward {Player.SkipForwardSeconds:0} seconds");
            AppendMenu(menu, enabled, (uint)Command.MiniPlayer, "&Mini player");
            AppendMenu(menu, MF_SEPARATOR, 0, null);
            AppendMenu(menu, MF_STRING, (uint)Command.Open, "&Open Ex Libris");
            AppendMenu(menu, MF_STRING, (uint)Command.Quit, "&Quit Ex Libris");
            SetMenuDefaultItem(menu, (uint)Command.Open, 0);

            // Without these two steps the menu doesn't close when you click elsewhere.
            SetForegroundWindow(_window);
            var chosen = TrackPopupMenuEx(menu, TPM_RETURNCMD | TPM_RIGHTBUTTON | TPM_NONOTIFY, x, y, _window, IntPtr.Zero);
            PostMessage(_window, WM_NULL, IntPtr.Zero, IntPtr.Zero);
            _menuOpen = false;
            if (chosen != 0) Run((Command)chosen);
        }
        finally
        {
            _menuOpen = false;
            DestroyMenu(menu);
        }
    }

    private static void Run(Command command)
    {
        Log.Info($"Notification area icon: {command}");
        switch (command)
        {
            case Command.PlayPause: Commands.Run(new LaunchAction.PlayPause()); break;
            case Command.SkipBack: if (Player.HasItem) Player.SkipBack(); break;
            case Command.SkipForward: if (Player.HasItem) Player.SkipForward(); break;
            case Command.MiniPlayer: MiniPlayer.Open(); break;
            case Command.Open: App.BringToFront(); break;
            case Command.Quit: App.Quit(); break;
        }
    }

    private static NOTIFYICONDATA NewData(uint flags) => new()
    {
        cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATA>(),
        hWnd = _window,
        uID = IconId,
        uFlags = flags,
        uCallbackMessage = CallbackMessage,
        hIcon = _icon,
        szTip = "",
        szInfo = "",
        szInfoTitle = "",
    };

    // Win32

    private delegate IntPtr WndProc(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    private const uint WM_NULL = 0x0000, WM_CONTEXTMENU = 0x007B, WM_COMMAND = 0x0111, WM_APP = 0x8000;
    private const uint NIN_SELECT = 0x0400, NIN_KEYSELECT = 0x0401;
    private const uint NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2, NIM_SETVERSION = 4, NOTIFYICON_VERSION_4 = 4;
    private const uint NIF_MESSAGE = 0x01, NIF_ICON = 0x02, NIF_TIP = 0x04, NIF_INFO = 0x10, NIF_SHOWTIP = 0x80;
    private const uint NIIF_NONE = 0, NIIF_RESPECT_QUIET_TIME = 0x80;
    private const uint MF_STRING = 0, MF_GRAYED = 0x01, MF_SEPARATOR = 0x800;
    private const uint TPM_RIGHTBUTTON = 0x02, TPM_NONOTIFY = 0x80, TPM_RETURNCMD = 0x100;
    private const uint IMAGE_ICON = 1, LR_LOADFROMFILE = 0x10;
    private const int SM_CXSMICON = 49, SM_CYSMICON = 50;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEX
    {
        public uint cbSize;
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIcon(uint message, ref NOTIFYICONDATA data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassEx(ref WNDCLASSEX windowClass);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(uint exStyle, string className, string windowName, uint style, int x, int y,
        int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr DefWindowProc(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string name);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? name);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadImage(IntPtr instance, string name, uint type, int width, int height, uint load);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll")]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool AppendMenu(IntPtr menu, uint flags, uint id, string? text);

    [DllImport("user32.dll")]
    private static extern bool SetMenuDefaultItem(IntPtr menu, uint item, uint byPosition);

    [DllImport("user32.dll")]
    private static extern uint TrackPopupMenuEx(IntPtr menu, uint flags, int x, int y, IntPtr window, IntPtr parameters);

    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(IntPtr menu);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr window);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
}
