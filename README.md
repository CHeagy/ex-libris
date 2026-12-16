# Ex Libris

An Audiobookshelf client for iPhone, Apple Watch, CarPlay, Mac and Windows.

- **iPhone, Apple Watch and Mac:** SwiftUI, one codebase (`ExLibris/`, Watch in `ExLibrisWatch/`).
- **Windows:** C# and WinUI 3 (`Windows/`, see `Windows/README.md`).
- **Download page:** https://lyfa.in/exlibris/

## Features

- Home rows, library browsing (books, series, authors, collections, playlists), search and filters
- Streaming and offline downloads, with progress synced to the server
- Player: chapters, speed, sleep timer, bookmarks, rewind after pausing
- EPUB and PDF reading, synced with the web reader
- Live updates from the server
- Book editing, Match and cover search
- Podcasts
- Administration: library scans, users, listening sessions, backups
- Listening stats
- iPhone: CarPlay, widgets, Live Activity, Siri and Shortcuts, alternate app icons
- Apple Watch: Now Playing controls, Continue Listening, complications (installed with the iPhone app from TestFlight)
- Mac: keyboard shortcuts, menu commands, mini player, volume control, `exlibris://` links, in-app updates

## Building

Requires Xcode 16 or later and [XcodeGen](https://github.com/yonaskolb/XcodeGen) (`brew install xcodegen`).

1. Run `xcodegen generate` after adding or removing files. `ExLibris.xcodeproj` is generated from `project.yml`.
2. Open `ExLibris.xcodeproj`.
3. Run the **ExLibris** scheme (iPhone) or **ExLibrisMac** (Mac).

- **Signing:** team `45A9XWT5JD`, bundle ID `in.lyfa.exlibris` for both apps.
- **CarPlay in the simulator:** I/O → External Displays → CarPlay.
- **Version:** `MARKETING_VERSION` in `project.yml`. The build number is the git commit count.
- **App icons:** edit `Design/AppIcons/`, then run `swift scripts/make-icons.swift`.

## Releasing

```bash
scripts/release.sh             # both apps
scripts/release.sh --ios       # iPhone only
scripts/release.sh --mac       # Mac only
scripts/release.sh --dry-run   # archive only
```

- **Changelog:** add an entry for the version and build to `site/exlibris/changelog/mac.json` or `ios.json` (Windows uses `windows.json`) and commit it first. It appears at https://lyfa.in/exlibris/changelog.html and becomes the Mac update's notes and the iPhone build's What to Test.
- **iPhone:** uploaded to TestFlight, then added to the Public beta group with the changelog entry as What to Test, and submitted for beta review. Public testers (https://testflight.apple.com/join/b9SUgkTf) get it once Apple approves it.
- **Mac:** signed with Developer ID, notarized, and published to `https://lyfa.in/updates/exlibris/mac/` for Sparkle.

Set these in your shell profile:

| Variable | Value |
|---|---|
| `ASC_KEY_ID`, `ASC_ISSUER_ID` | App Store Connect API key. The `.p8` file goes in `~/.appstoreconnect/private_keys/`. |
| `EXLIBRIS_UPDATES_HOST` | `lyfa@lyfa.in`. Without it, upload `build/release/<build>/upload/mac/` yourself: the zip, then `appcast.xml`. |

Requirements:

- A clean working tree and a new commit for each release.
- **Developer ID Application certificate** in the login keychain.
- **Sparkle signing key** in the login keychain, account `exlibris`. The public key is `SUPublicEDKey` in `ExLibrisMac/Info.plist`.

Other scripts:

- `scripts/publish-mac.sh <build>` publishes a Mac build that was already made.
- `scripts/publish-site.sh` publishes `site/exlibris/`. It stops if this copy is behind `origin/main`, so it never undoes another session's changes.
- `swift scripts/testflight.swift public <build>` adds an uploaded iPhone build to the public beta and submits it for review.
- To test an update, run `open -n --env EXLIBRIS_UPDATE_FEED=<appcast URL> "/Applications/Ex Libris.app"`.

## Code map

| Path | Contents |
|---|---|
| `ExLibris/API` | Server API, models, image cache, Keychain |
| `ExLibris/App` | App state, live updates, bookmarks, playlists, collections |
| `ExLibris/Player` | Playback, Now Playing, sync, widgets bridge |
| `ExLibris/Views` | SwiftUI screens shared by iPhone and Mac |
| `ExLibris/Reader` | E-book storage and reader ([epub.js](https://github.com/futurepress/epub.js), [JSZip](https://github.com/Stuk/jszip); licenses in `Web/`) |
| `ExLibris/CarPlay` | CarPlay |
| `ExLibris/Mac` | Mac app, window, menus, mini player, volume, links, updater |
| `ExLibris/Watch` | iPhone side of the Watch connection |
| `ExLibrisWidgets` | Widgets and Live Activity |
| `ExLibrisWatch` | Apple Watch app |
| `ExLibrisWatchWidgets` | Watch complications |
| `WatchShared` | Messages shared by iPhone and Watch |
| `Windows` | Windows app |
| `site` | Download page |
| `scripts` | Build, release and publishing scripts |
