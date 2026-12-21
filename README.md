<p align="center">
  <img src="Design/readme-banner.png" alt="Ex Libris — An Audiobookshelf client. An open book framed by headphones.">
</p>

<p align="center">
  <a href="https://github.com/CHeagy/ex-libris/actions/workflows/build.yml"><img src="https://github.com/CHeagy/ex-libris/actions/workflows/build.yml/badge.svg?branch=main" alt="Build"></a>
  <a href="LICENSE"><img src="https://img.shields.io/github/license/CHeagy/ex-libris?color=dfb317" alt="License: MIT"></a>
  <a href="https://lyfa.in/exlibris/"><img src="https://img.shields.io/badge/iOS-17%2B-fe7d37?logo=apple&amp;logoColor=white" alt="iOS 17 or later"></a>
  <a href="https://lyfa.in/exlibris/"><img src="https://img.shields.io/badge/macOS-14%2B-000000?logo=apple&amp;logoColor=white" alt="macOS 14 or later"></a>
  <a href="https://lyfa.in/exlibris/"><img src="https://img.shields.io/badge/Windows-10%2B-0078d4?logo=data%3Aimage%2Fsvg%2Bxml%3Bbase64%2CPHN2ZyB4bWxucz0iaHR0cDovL3d3dy53My5vcmcvMjAwMC9zdmciIHZpZXdCb3g9IjAgMCAxNiAxNiI%2BPHBhdGggZmlsbD0iI2ZmZiIgZD0iTTAgMGg3LjV2Ny41SDB6TTguNSAwSDE2djcuNUg4LjV6TTAgOC41aDcuNVYxNkgwek04LjUgOC41SDE2VjE2SDguNXoiLz48L3N2Zz4%3D" alt="Windows 10 or later"></a>
  <a href="https://github.com/CHeagy/ex-libris"><img src="https://img.shields.io/github/languages/count/CHeagy/ex-libris?color=44cc11" alt="Languages"></a>
  <a href="https://github.com/CHeagy/ex-libris/commits/main"><img src="https://img.shields.io/github/last-commit/CHeagy/ex-libris?color=8a2be2" alt="Last commit"></a>
</p>

An [Audiobookshelf](https://www.audiobookshelf.org) client for iPhone, Mac and Windows.
Not affiliated with the Audiobookshelf project.

- **Download:** https://lyfa.in/exlibris/
- **Documentation:** https://lyfa.in/exlibris/docs/
- **Changelog:** https://lyfa.in/exlibris/changelog.html

<p align="center"><img src="Design/Screenshots/home.png" alt="Ex Libris Home page on iPhone, Mac and Windows" width="760"></p>

<div align="center">

| Platform | Language and framework | Source |
|---|---|---|
| iPhone, Mac | Swift, SwiftUI | `ExLibris/`, `ExLibrisMac/`, `ExLibrisWatch/`, `Shared/` |
| Windows | C#, WinUI 3, .NET 10 | `Windows/` ([Windows/README.md](Windows/README.md)) |

</div>

## Features

- Home rows, library browsing (books, series, authors, collections, playlists), search and filters
- Streaming and offline downloads, with progress synced to the server
- Player: chapters, speed, sleep timer, bookmarks, rewind after pausing
- EPUB and PDF reading, synced with the web reader
- Live updates from the server
- Playing on one device pauses the others on the same account (a setting, on by default)
- Book editing, Match and cover search
- Podcasts
- Administration: library scans, users, listening sessions, backups
- Listening stats
- iPhone: CarPlay, widgets, Live Activity, Siri and Shortcuts, alternate app icons
- Apple Watch: Now Playing controls, Continue Listening, complications; installed with the iPhone app
- Mac: keyboard shortcuts, menu commands, mini player, menu bar item, volume control, notifications, `exlibris://` links, in-app updates
- Windows: keyboard shortcuts, mini player, notification area icon, notifications, `exlibris://` links, in-app updates

## Apple apps

### Requirements

- Xcode 16 or later
- [XcodeGen](https://github.com/yonaskolb/XcodeGen): `brew install xcodegen`

### Build

1. `xcodegen generate`. `ExLibris.xcodeproj` is generated from `project.yml`; regenerate after adding or removing
   files.
2. Open `ExLibris.xcodeproj`.
3. Run the **ExLibris** scheme (iPhone) or **ExLibrisMac** (Mac).

| Setting | Value |
|---|---|
| Signing team | `45A9XWT5JD` |
| Bundle ID | `in.lyfa.exlibris` (both apps) |
| Version | `MARKETING_VERSION` in `project.yml`; raised for each release: minor for new features (1.5 → 1.6), patch for fixes only (1.6 → 1.6.1) |
| Build number | git commit count |
| App icons | `Design/AppIcons/`, generated with `swift scripts/make-icons.swift` |

CarPlay in the simulator: I/O › External Displays › CarPlay.

### Release

```bash
scripts/release.sh             # both apps
scripts/release.sh --ios       # iPhone only
scripts/release.sh --mac       # Mac only
scripts/release.sh --dry-run   # archive only
```

| Platform | Result |
|---|---|
| iPhone | Uploaded to TestFlight, added to the Public beta group with the changelog entry as What to Test, and submitted for beta review. Public beta: https://testflight.apple.com/join/b9SUgkTf |
| Mac | Signed with Developer ID, notarized, and published to `https://lyfa.in/updates/exlibris/mac/` for Sparkle. |

Before a release:

- An entry for the version and build in `site/exlibris/changelog/mac.json` or `ios.json`, committed. It becomes the
  Mac update's notes and the iPhone build's What to Test.
- A clean working tree and a new commit.
- **Developer ID Application** certificate in the login keychain.
- **Sparkle signing key** in the login keychain, account `exlibris`. Public key: `SUPublicEDKey` in
  `ExLibrisMac/Info.plist`.

Environment variables:

| Variable | Value |
|---|---|
| `ASC_KEY_ID`, `ASC_ISSUER_ID` | App Store Connect API key. The `.p8` file is read from `~/.appstoreconnect/private_keys/`. |
| `EXLIBRIS_UPDATES_HOST` | ssh address of the update server. Unset: the Mac build stays in `build/release/<build>/upload/mac/` for manual upload (the zip, then `appcast.xml`). |
| `EXLIBRIS_UPDATE_FEED` | Appcast URL read in place of the published one. Test: `open -n --env EXLIBRIS_UPDATE_FEED=<URL> "/Applications/Ex Libris.app"` |

## Scripts

| Script | Function |
|---|---|
| `scripts/release.sh` | Builds and publishes the Apple apps (above). |
| `scripts/publish-mac.sh <build>` | Publishes an existing Mac build. |
| `scripts/test-mac.sh [--open]` | Builds a Mac test copy from the working copy, signed with Developer ID like a release so it shares the installed app's keychain access. `build/test/Ex Libris.app`. |
| `scripts/publish-site.sh` | Publishes `site/exlibris/`. Stops when the working copy is behind `origin/main`. |
| `swift scripts/testflight.swift public <build>` | Adds an uploaded iPhone build to the public beta and submits it for review. |
| `swift scripts/make-icons.swift` | Generates the app icons from `Design/AppIcons/`. |
| `scripts/set-build-number.sh` | Build phase: sets `CFBundleVersion` to the git commit count. |
| `Windows/build-release.ps1` | Builds, signs and publishes the Windows installer ([Windows/README.md](Windows/README.md)). |

## Website

`site/exlibris/`, published to https://lyfa.in/exlibris/.

| Path | Contents |
|---|---|
| `index.html` | Download page |
| `changelog.html`, `changelog/<platform>.json` | Changelog; one JSON file each for `ios`, `mac` and `windows`, newest first |
| `versions.html` | Older versions |
| `docs/` | Documentation |
| `privacy.html` | Privacy policy |

## Code map

| Path | Contents |
|---|---|
| `ExLibris/API` | Server API, models, image cache, Keychain |
| `ExLibris/App` | App state, live updates, bookmarks, playlists, collections |
| `ExLibris/Player` | Playback, Now Playing, sync, widgets bridge |
| `ExLibris/Views` | SwiftUI screens shared by iPhone and Mac |
| `ExLibris/Reader` | E-book storage and reader ([epub.js](https://github.com/futurepress/epub.js), [JSZip](https://github.com/Stuk/jszip); licenses in `Web/`) |
| `ExLibris/CarPlay` | CarPlay |
| `ExLibris/Mac` | Mac app, window, menus, mini player, menu bar item, volume, links, notifications, updater |
| `ExLibris/Watch` | iPhone side of the Watch connection |
| `ExLibrisMac` | Mac target's Info.plist and entitlements |
| `Shared` | Now Playing state and playback intents, shared by the app, widgets and Watch targets |
| `ExLibrisWidgets` | Widgets and Live Activity |
| `ExLibrisWatch` | Apple Watch app |
| `ExLibrisWatchWidgets` | Watch complications |
| `WatchShared` | Messages shared by iPhone and Watch |
| `Design` | App icon sources, README banner and screenshots |
| `Windows` | Windows app |
| `site` | Website |
| `scripts` | Build, release and publishing scripts |
| `.github/workflows/build.yml` | CI: Windows build and tests; iPhone, Watch and Mac builds without signing. Runs on pushes to `main` and on pull requests. |
| `PLANNING.md` | Planned work |

## License

[MIT](LICENSE). Bundled third-party code keeps its own license:

| Component | License | Location |
|---|---|---|
| [epub.js](https://github.com/futurepress/epub.js) | BSD 2-Clause | `ExLibris/Reader/Web/epubjs-LICENSE.txt`, `Windows/ExLibris.App/Reader/Web/epubjs-LICENSE.txt` |
| [JSZip](https://github.com/Stuk/jszip) | MIT (dual-licensed MIT or GPLv3) | `ExLibris/Reader/Web/jszip-LICENSE.txt`, `Windows/ExLibris.App/Reader/Web/jszip-LICENSE.txt` |
