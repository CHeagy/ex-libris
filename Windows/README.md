# Ex Libris for Windows

C#, WinUI 3, .NET 10. Solution: `ExLibris.Windows.sln`.

## Build and test

```
dotnet build ExLibris.App
dotnet test ExLibris.Tests
```

## Release

1. Raise `<Version>` in `ExLibris.App/ExLibris.App.csproj`.
2. Add the version to `../site/exlibris/changelog/windows.json`, newest first: its date and a line per change.
   The app's update banner and the download page link to it at https://lyfa.in/exlibris/changelog.html.
3. `powershell -ExecutionPolicy Bypass -File build-release.ps1`
   (needs Inno Setup 6: `winget install JRSoftware.InnoSetup`).
4. With `EXLIBRIS_UPDATES_HOST` set to the server's ssh address (e.g. `you@lyfa.in`), step 3 also
   publishes: `publish-release.ps1` copies `changelog/windows.json` to `/var/www/lyfa.in/exlibris/changelog/`, then the installer, then `setup-x64.json`, into
   `/var/www/lyfa.in/updates/exlibris/windows/` (or `$EXLIBRIS_UPDATES_DIR/windows`) and checks
   `https://lyfa.in/updates/exlibris/windows/` serves them. Run it on its own to publish a build already made,
   or after editing the changelog. It never copies the site's pages: publish those with `scripts/publish-site.sh` from an up-to-date `main`.

- Signing key: `%USERPROFILE%\.exlibris-release` (never in the repository). Public key:
  `ExLibris.App/Services/UpdateConfig.cs`. Tool: `Tools/ReleaseSigner`.
- `Installer/ExLibris.iss` and the `.ps1` files must stay plain ASCII. Never change the AppId.
- After changing trimming settings or adding a library, try every page, playback, the reader and
  Check for Updates in a published build.
- Test feed: set `EXLIBRIS_UPDATE_FEED` to another `setup-x64.json`.
- Test switches (`--page=`, `--admin=`, `--open-first`, `--play`, `--mute`, `--no-progress`, `--snapshot=` and
  others in `Helpers/TestHooks.cs` callers) work in Debug builds, and in Release builds only with
  `EXLIBRIS_TEST_HOOKS=1`.
- Accessibility: `--tab-walk=40` (or keys such as `--tab-walk=TTTRRDD`: Tab, Right, Down, …) moves focus the way
  those keys do and logs each stop with the name Narrator reads, flagging any with no name. Page titles are
  level-1 headings and section titles level-2, so Narrator's H key jumps between them (in scan mode,
  Caps Lock+Space); `--headings` logs them. The position slider (`Controls/TimeSlider.cs`) wraps a Slider that
  has no automation peer: the built-in one reports every playback tick to Narrator and fails fast with a
  non-slider peer. Test runs with `--no-progress` also leave the recently played list alone.

## Keyboard

Ctrl+P play or pause, Ctrl+Left/Right skip, Ctrl+Shift+Left/Right chapters, Ctrl+Up/Down volume, Ctrl+B bookmark,
Ctrl+L the playing book, Ctrl+1-9 sidebar sections, Ctrl+F search, F5 refresh, Alt+Left back.
On a playlist or collection you can edit: Alt+Up/Down moves the focused book, Delete removes it.
On a book's Edit Details page: Ctrl+S saves.
On Listening Stats, the Left and Right arrow keys (and Home and End) step through the chart's days.
The taskbar preview has Back, Play/Pause and Forward buttons while a book is loaded. Right-click the taskbar icon for
Continue Listening (or just Resume Listening when Windows' recent-items setting is off); `--listen <itemId>` and
`--resume` do the same from a command line.
Ctrl+Shift+M (or the button by the player's close button) switches to the mini player: a small window kept above
other windows (`Services/MiniPlayer.cs`, `Controls/MiniPlayerView.xaml`). It minimizes the main window; Ctrl+Shift+M,
its Back button or its close button bring the main window back. It remembers where it was moved to. Test switch:
`--mini` (or `--mini=file.png` to save a picture of it) opens it once something plays.

Shortcuts that belong to a whole page or window (the pages' F5, Ctrl+F and Escape, and ShellPage's and the mini
player's) need `KeyboardAcceleratorPlacementMode="Hidden"` on that page or window. Otherwise WinUI shows one of them
("Alt+Left", "F5") as a tooltip wherever the pointer rests on something with no tooltip of its own. `--log-tooltips`
logs each tooltip as it opens.

Only one copy runs per install folder: opening it again brings the running window forward.

Closing the window while a book plays keeps it playing, with an icon in the notification area by the clock
(`Services/TrayIcon.cs`, built on `Shell_NotifyIcon`; Settings ▸ Playback turns it off). Selecting the icon (click, or
Win+B then Enter) opens the window again. Its menu (right-click, or Shift+F10) has Play/Pause, Back, Forward, Mini
player, Open and Quit. A one-time notification says where Ex Libris went. Closing while paused or stopped still quits.
Testing tip: the menu only behaves (closes, takes keys) when Windows lets the app come to the front, which it does
for a real right-click but not for a test script posting messages.

## Data

`%LOCALAPPDATA%\ExLibris`: settings, cached server answers, downloads, bookmarks, logs.
Sign-in: Windows Credential Locker.
