# Ex Libris for Windows

C#, WinUI 3 (Windows App SDK 2.7, unpackaged, self-contained), .NET 10, MVVM with CommunityToolkit.Mvvm.
Solution: `ExLibris.Windows.sln`.

Documentation: https://lyfa.in/exlibris/docs/ (source: `../site/exlibris/docs/`). `DocsSiteTests` checks every link
and anchor between its pages; `ShortcutLinkTests` checks every `exlibris://` link on `shortcut-links.html`.

## Projects

| Path | Contents |
|---|---|
| `ExLibris.App` | WinUI app: `Views`, `ViewModels`, `Controls`, `Services` (player, downloads, updater, notification area icon, notifications), `Helpers` (test switches, window pictures), `Reader` (EPUB and PDF reader web files) |
| `ExLibris.Core` | Platform-neutral code: `Api` (Audiobookshelf client and models), `Browse`, `Downloads`, `Playback`, `Storage` (settings, cache, launch actions), `Updates` (manifest and signature check), `Net`, `Text`, `Diagnostics` |
| `ExLibris.Tests` | xUnit tests against a fake server (`TestSupport.cs`); no network access |
| `Tools/ReleaseSigner` | Update signing key: `keygen`, `pubkey`, `sign` |
| `Installer` | Inno Setup script (`ExLibris.iss`); zip installer scripts for `build-release.ps1 -LegacyZip` |

## Build and test

Requires the .NET 10 SDK (`global.json`).

```
dotnet build ExLibris.App
dotnet test ExLibris.Tests
```

Builds produce no warnings.

## Release

1. `<Version>` in `ExLibris.App/ExLibris.App.csproj`.
2. An entry in `../site/exlibris/changelog/windows.json`, newest first: version, date, one line per change.
   The update banner and the download page link to https://lyfa.in/exlibris/changelog.html.
3. `powershell -ExecutionPolicy Bypass -File build-release.ps1`

`build-release.ps1 [-Version <x.y.z>] [-LegacyZip]` publishes a trimmed, self-contained win-x64 build, builds the
installer with Inno Setup 6 (`winget install JRSoftware.InnoSetup`), signs it, and writes
`dist/upload/windows/ExLibris-Setup-<version>-x64.exe` and `setup-x64.json`. With `EXLIBRIS_UPDATES_HOST` set, it then
runs `publish-release.ps1`.

`publish-release.ps1 [-Version <x.y.z>]` copies, in order, `changelog/windows.json` to the site's `changelog/`, the
installer, then `setup-x64.json`, and checks that `https://lyfa.in/updates/exlibris/windows/` serves them. It does not
copy the site's pages; `../scripts/publish-site.sh` does, from an up-to-date `main`.

| Variable | Value | Default |
|---|---|---|
| `EXLIBRIS_UPDATES_HOST` | ssh address of the update server | none: no upload |
| `EXLIBRIS_UPDATES_DIR` | Update folder on the server | `/var/www/lyfa.in/updates/exlibris` |
| `EXLIBRIS_SITE_DIR` | Site folder on the server | `/var/www/lyfa.in/exlibris` |
| `EXLIBRIS_UPDATE_FEED` | `setup-x64.json` URL read by the app in place of the published one | |
| `EXLIBRIS_TEST_HOOKS` | `1` enables the test switches in a Release build | |

Constraints:

- Signing key: `%USERPROFILE%\.exlibris-release`, encrypted to the Windows account; never in the repository. Public
  key: `ExLibris.App/Services/UpdateConfig.cs`.
- `Installer/ExLibris.iss` and the `.ps1` files are plain ASCII.
- The installer's AppId never changes.
- After a change to trimming settings or a new library: check every page, playback, the reader and Check for Updates
  in a published build.

## Test switches

Debug builds, or Release builds with `EXLIBRIS_TEST_HOOKS=1`. Defined in `Helpers/TestHooks.cs`.

| Switch | Effect |
|---|---|
| `--page=<section>` | Opens `home`, `books`, `series`, `authors`, `lists`, `downloads`, `stats`, `settings` or `admin` |
| `--admin=<section>` | Opens that section of Administration |
| `--open-item=<itemId>` | Opens a book or podcast |
| `--open-first` | Opens the first entry on Home, Series or Authors |
| `--search=<text>` | Searches Books |
| `--play`, `--download`, `--remove-download`, `--read`, `--zoom-cover` | Runs that action on the opened book |
| `--menu-first` | Opens the first book menu after 8 seconds |
| `--mini[=<file.png>]` | Opens the mini player once something plays; with a file, saves a picture of it |
| `--mute` | Plays silently |
| `--no-progress` | Sends no listening progress and leaves the recently played list unchanged |
| `--reader-file=<path>` | Opens a local EPUB or PDF in the reader |
| `--reader-turn=<n>`, `--reader-shot=<file.png>` | Turns n pages in the reader; saves a picture of it |
| `--snapshot=<file.png>`, `--snapshot-delay=<seconds>` | Saves a picture of the main window (default delay 4) |
| `--spoil-token` | Replaces the access token with an invalid one at start-up |
| `--tab-walk=<n or keys>` | Moves focus n Tab presses, or by keys such as `TTRRDD` (`T` Tab, `R` Right, `L` Left, `U` Up, `D` Down), and logs each stop's accessible name; stops with no name are flagged |
| `--headings` | Logs the headings and their levels |
| `--log-tooltips` | Logs each tooltip as it opens |

Logs: `%LOCALAPPDATA%\ExLibris\Logs`.

## Implementation notes

| Area | Source | Notes |
|---|---|---|
| Keyboard shortcuts | `Views/ShellPage.xaml.cs`, each page | Page- and window-wide accelerators need `KeyboardAcceleratorPlacementMode="Hidden"`; otherwise WinUI shows one as a tooltip on elements without one. List: https://lyfa.in/exlibris/docs/keyboard-shortcuts.html |
| Back | `Controls/BackButton.cs`, `Services/Navigation.cs` | Top left of the page area, level with the menu button; shown while the frame can go back. Alt+Left and the mouse back button do the same. |
| Headings | all pages | Page titles are level-1 headings, section titles level-2. |
| Position slider | `Controls/TimeSlider.cs` | Wraps a Slider with no automation peer: the built-in peer reports every playback tick to Narrator. |
| Single instance | `Program.cs` | One copy per install folder; a second launch hands its command line to the running copy. |
| Mini player | `Services/MiniPlayer.cs`, `Controls/MiniPlayerView.xaml` | Always-on-top window; minimizes the main window; remembers its position. Ctrl+Shift+M. |
| Notification area icon | `Services/TrayIcon.cs` (`Shell_NotifyIcon`) | Closing the window while playing keeps playing. Menu: Play/Pause, Back, Forward, Mini player, Open, Quit. The menu closes and takes keys only when Windows lets the app take the foreground, as for a real right-click. |
| Start with Windows | `Services/Startup.cs` | Off by default. Adds `"ExLibris.exe" --background` to the user's Run key; respects Task Manager's Startup apps setting. Installed copy only. |
| Notifications | `Services/Notifications.cs` (`AppNotificationManager`) | Download finished or failed, sleep timer's last minute (15 More Minutes, Turn Off Timer), book or episode finished. Not shown while an Ex Libris window is in front. |
| Shortcut links | `ExLibris.Core/Storage/LaunchAction.cs`, `Services/Commands.cs` | `exlibris://` scheme, registered by the installer under `HKCU\Software\Classes\exlibris`. Links only control playback and open pages; unrecognised links are ignored. Reference: https://lyfa.in/exlibris/docs/shortcut-links.html |
| Command line | `ExLibris.Core/Storage/LaunchAction.cs`, `Program.cs` | `--listen <itemId> [--episode <id>]`, `--resume`, `--background`, `--quit`, `--unregister`. A command line carrying an `exlibris://` link ignores `--quit` and `--unregister`. Reference: https://lyfa.in/exlibris/docs/command-line.html |
| Taskbar | `Services/Taskbar.cs` | Back, Play/Pause and Forward buttons; Continue Listening jump list. |
| Uninstall | `Installer/ExLibris.iss` | Runs `ExLibris.exe --quit` and `--unregister`; removes the Run entry. |
| Settings | `Views/SettingsPage.xaml` | Labels and switches only. |

## Data

| Data | Location |
|---|---|
| Settings, cached server responses, downloads, bookmarks, logs | `%LOCALAPPDATA%\ExLibris` |
| Sign-in | Windows Credential Locker |
