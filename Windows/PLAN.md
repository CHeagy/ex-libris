# Ex Libris for Windows: the plan

A native Windows version of Ex Libris, the Audiobookshelf client that already exists for iPhone,
CarPlay and Mac (SwiftUI, in `ExLibris/`). None of the Swift code runs on Windows, so this is a new
app; what carries over is everything learned about the server (below) and the EPUB reader page.

Written for a Claude Code session running on the Windows PC. Start it in this repository's folder
and ask it to "build the Windows version of Ex Libris from Windows/PLAN.md".

## Approach

- **C# and WinUI 3** (Windows App SDK), .NET 9, MVVM with CommunityToolkit.Mvvm. Native, like the
  Apple apps.
- **Playback:** `Windows.Media.Playback.MediaPlayer`. It gives the system media controls (media
  keys, the volume flyout, the lock screen) through `SystemMediaTransportControls`.
- **E-books:** WebView2 hosting the same `ExLibris/Reader/Web/reader.html`, `epub.min.js` and
  `jszip.min.js` (copy them; keep their license files). Serve them and the book from a virtual
  host (`CoreWebView2.SetVirtualHostNameToFolderMapping`) so nothing is fetched from the network.
  The page talks to the app with `window.chrome.webview.postMessage` instead of
  `window.webkit.messageHandlers.reader.postMessage`; add a tiny shim rather than changing the page
  twice. PDFs open in WebView2's built-in PDF viewer.
- **Storage:** tokens in the Windows Credential Locker (`PasswordVault`); settings in
  `ApplicationData.Current.LocalSettings` (or a JSON file if the app is unpackaged); downloads,
  e-books and cached server answers under `%LOCALAPPDATA%\ExLibris`.
- **Code lives here, in `Windows/`,** as `Windows/ExLibris.Windows.sln`, so both versions share the
  README and history.

Install on the PC: Visual Studio 2022 Community with the "WinUI application development" workload
(it brings the .NET SDK and the Windows App SDK), and Git.

## First version (in this order)

1. **Sign-in:** server address, username, password. Remember the server; keep the account signed
   in across launches.
2. **Browse:** library picker; Home (the server's shelves); Library grid (books, sort, search,
   paging); series, authors and lists (collections and playlists) with their pages.
3. **Book page:** cover (tap for full screen), title, authors, narrators, series links, duration,
   description, chapters; Play/Resume, Download, Mark as Finished; Read for e-books.
4. **Playback:** start a session, stream, sync progress, pause/resume, skip forward/back, chapter
   list, speed, sleep timer, system media controls; resume where you left off on any device.
5. **Offline downloads:** download a book's audio files (and e-book), play from disk, save
   progress locally while offline and send it later.
6. **E-books:** EPUB and PDF reader with your place synced.
7. **Live updates:** the server's live connection (see below).

Since: right-click menus, Settings and Change Password, the installer and in-app updates, and
**bookmarks** (as in the Apple app: the player bar's bookmark button or Ctrl+B saves the moment,
named after the chapter; the player's Chapters and Bookmarks list and the book page list them;
rename and delete from the right-click or keyboard menu. Kept with your account on the server, so
they match the Apple app and web player; made offline, they wait in `bookmarks.json` and are sent
in order. Podcast episodes can't have them).

Later: editing details and covers, collection and playlist editing, listening stats, admin
screens, podcasts, a tray icon and mini player.

## How the server works (what the Apple apps rely on)

Shapes follow Audiobookshelf 2.38. The server's own source is the reference
(github.com/advplyr/audiobookshelf, `server/`); the Swift code in `ExLibris/API/` is a working
example of every call.

### Signing in and tokens
- `POST {server}/login` with `{username, password}` and the header `x-return-tokens: true`. The
  answer's `user` has `accessToken` (JWT, about an hour) and `refreshToken`; old servers give only
  `token`, which doesn't expire.
- Send `Authorization: Bearer <accessToken>` on every request. On a 401, `POST {server}/auth/refresh`
  with header `x-refresh-token: <refreshToken>`, store both new tokens, retry once. Share one
  refresh between concurrent requests. A 401 from refresh means signed out.
- Sign out: `POST {server}/logout` with `x-refresh-token`.
- Try `https://` first, fall back to `http://` for servers without TLS, and switch to https for
  good if the server redirects there. A server can live under a path (`https://host/abs`); keep
  the whole base URL.

### Reading
- `GET api/me`: the account, with `mediaProgress[]`, `bookmarks[]`, `permissions` (`update`,
  `upload`, `delete`, `download`) and `type` (root, admin, user, guest).
- `GET api/libraries`; `GET api/libraries/:id/personalized` (Home shelves);
  `GET api/libraries/:id/items?limit=&page=&sort=&desc=&filter=&minified=1`;
  `GET api/libraries/:id/series`, `/authors`, `/collections`, `/playlists`, `/search?q=`.
- `GET api/items/:id?expanded=1` (a book page); `GET api/authors/:id?include=items`;
  `GET api/collections/:id`; `GET api/playlists/:id`; `GET api/me/items-in-progress`.
- Covers: `GET api/items/:id/cover?width=600&format=jpeg` (keeps the aspect ratio); without the
  query you get the original. Covers need the auth header. Covers that aren't square are shown
  whole over a blurred wash of their own colours, like the web app.

### Playing
- `POST api/items/:id/play` (or `/play/:episodeId`) with
  `{deviceInfo:{deviceId, clientName, clientVersion, manufacturer, model}, forceDirectPlay:false,
  forceTranscode:false, mediaPlayer, supportedMimeTypes:[...]}`. The answer is a playback session:
  `id`, `audioTracks[]` (each with `startOffset`, `duration`, `contentUrl`), `chapters[]`,
  `currentTime`.
- Stream from `public/session/:sessionId/track/:index`, using each track's own `index` (from 1),
  which needs no token and so keeps working after the access token rotates. If the server
  transcodes instead, use the track's `contentUrl` with the auth header. A book can be several files: treat them as one timeline using
  `startOffset`.
- `POST api/session/:id/sync` with `{currentTime, timeListened, duration}` every 15 seconds while
  playing, and on pause; `POST api/session/:id/close` with the same when stopping (or with no body
  if nothing was listened, so progress isn't touched). If the server restarted and forgot the
  session, open a new one at the same position.
- Offline: `PATCH api/me/progress/:itemId` with `{currentTime, duration, progress}`, unless the
  server already has a newer `lastUpdate` from another device.
- `PATCH api/me/progress/:itemId` with `{isFinished: true|false}`;
  `DELETE api/me/progress/:progressId` to reset;
  `GET api/me/progress/:progressId/remove-from-continue-listening` hides a book from Continue
  Listening (the items-in-progress list ignores that flag; filter it yourself).
- When the app is paused and another device has newer progress for the loaded book, move to it.
- After a pause of an hour or more, rewind 15 seconds on resume (not past the chapter start).

### E-books
- `GET api/items/:id/ebook` downloads the file; the item's `media.ebookFile` (expanded) or
  `media.ebookFormat` (minified) says it's there and which format. Save it so it reads offline.
- Your place: `PATCH api/me/progress/:itemId` with `{ebookLocation, ebookProgress}`. The location
  is an EPUB CFI or a PDF page number, the same as the web reader, so the two agree. Only the
  fields sent are changed. Send a few seconds after the last page turn.
- Open at the newer of the server's place and this device's, but listening to the audio also
  updates `lastUpdate`: remember the server's location when saving locally, and if the server
  still has it, nobody read on elsewhere.

### Live updates
The server speaks Socket.IO 4 at `{server}/socket.io/?EIO=4&transport=websocket` (use
`ClientWebSocket`; no library needed). Packets: `0{...}` opens (gives `pingInterval` and
`pingTimeout`), the server sends `2` and you answer `3`, send `40` to join, then send
`42["auth","<accessToken>"]`. The server answers `42["init",{userId,...}]` or `auth_failed` (refresh
the token, try once more). Events arrive as `42["name",data]`:
- `user_item_progress_updated` `{sessionId, data: progress}`: update that book's progress;
  ignore the reload if `sessionId` is this device's own session.
- `user_updated`: the whole account as `api/me` gives it, but only if its `id` is yours (admins
  receive it for users they edit).
- `item_updated`, `items_updated`, `item_added`, `items_added`, `item_removed`, `episode_added`:
  reload the book page, Home and the library.
- `collection_*`, `playlist_*`, `library_*`: reload those lists.

Gather bursts (a library scan) and reload each screen once, a couple of seconds after the last
event. Reconnect with a growing pause (up to a minute), at once when the network returns, and
reload progress after a gap since events sent meanwhile are lost.

### Editing and lists (later)
- Edit: `PATCH api/items/:id/media` with `{metadata:{title, subtitle, authors:[{name}], narrators,
  series:[{name, sequence}], genres, publishedYear, publisher, description, isbn, asin, language,
  explicit, abridged}, tags}`; null clears a field. Cover: `POST api/items/:id/cover` with `{url}`.
  Match: `GET api/search/books?title&author&provider&id`, `GET api/search/covers`,
  `GET api/search/providers`. Needs the `update` permission (covers: `upload`).
- Collections (shared, need `update`; deleting needs `delete`): `POST api/collections`
  `{libraryId, name, books:[id]}`, `POST api/collections/:id/book` `{id}`,
  `DELETE api/collections/:id/book/:bookId`, `PATCH api/collections/:id` `{name, description}` or
  `{books:[ids in order]}`, `DELETE api/collections/:id`.
- Playlists (your own): `POST api/playlists` `{libraryId, name, items:[{libraryItemId,
  episodeId}]}`, `POST api/playlists/:id/item`, `DELETE api/playlists/:id/item/:itemId[/:episodeId]`
  (removing the last item deletes the playlist), `PATCH api/playlists/:id` `{name}` or
  `{items:[...whole list in order]}`.
- Bookmarks: `POST`/`PATCH api/me/item/:id/bookmark` `{time, title}`,
  `DELETE api/me/item/:id/bookmark/:time`.

## Behaviour worth keeping from the Apple apps

- Offline: show the last copy of each server answer when the server can't be reached; a
  Downloaded row on Home; progress saved locally and sent later.
- "Online" means the server actually answers, not just that there's a network (hotel and plane
  Wi-Fi block everything behind a sign-in page); while it's out of reach, check every 30 seconds.
- Long-press (right-click on Windows) menus on any book: Play, View Book/Author/Series, Add to
  Playlist, Download or Remove, Mark as Finished, Hide from Continue Listening, Reset Progress.
- Sign-out clears tokens, cached answers, downloaded e-books and positions.

## Releasing

An unpackaged, self-contained build in an installer, `ExLibris-Setup-<version>-x64.exe` (Inno
Setup 6; per-user, no administrator rights), which updates itself from
https://lyfa.in/updates/exlibris/.

- **Making a release:** raise `<Version>` in ExLibris.App.csproj, then run
  `powershell -ExecutionPolicy Bypass -File Windows\build-release.ps1 -Notes "What's new"`. It needs
  Inno Setup 6 (`winget install JRSoftware.InnoSetup`) and makes, in `Windows\dist\upload\windows\`,
  the installer and its signed `setup-x64.json`. Upload both into `updates/exlibris/windows/` on the
  server: the installer first.
- **Installing:** the installer (`Windows/Installer/ExLibris.iss`) puts the app in
  `%LOCALAPPDATA%\Programs\Ex Libris`, adds a Start menu shortcut (desktop optional) and a Settings >
  Apps entry; uninstalling closes the app first and asks whether to remove your data too. Keep its
  AppId: it's how a new version replaces the old one.
- **Updating:** the installed app reads `windows/setup-<x64|arm64>.json` at launch (at most once a
  day) and from Settings. It offers a version only if it is newer, made for this platform, and signed
  by the release key; the download must match the signed size and SHA-256. Installing saves your
  place, runs the installer with `/VERYSILENT /UPDATE=1 /DIR=<its own folder>` and closes; the
  installer replaces the app and reopens it (log: `%LOCALAPPDATA%\ExLibris\Logs\update.log`).
  `mac/` on the server is left for the Mac app, with its own files.
- **The 0.2.0 zip:** copies installed from it read `windows/latest-x64.json` and expect a zip with
  `Install.ps1` (`Windows/Installer/*.ps1`, `*.cmd`, `README.txt`, kept for this). 0.3.0 was also
  published that way (`build-release.ps1 -LegacyZip`), so they update to 0.3.0, which then reads
  `setup-x64.json`; installing over a zip copy removes the zip installer's leftovers. No need to
  publish zips again. These scripts must stay plain ASCII (Windows PowerShell 5.1 misreads UTF-8
  without a BOM), as must ExLibris.iss.
- **The signing key** (ECDSA P-256) is in `%USERPROFILE%\.exlibris-release`, encrypted to the Windows
  account that made it; never in the repository. `Windows/Tools/ReleaseSigner` makes it (`keygen`,
  once) and signs releases; the app has the public half in `Services/UpdateConfig.cs`. If it's lost,
  make a new key, put its public half in UpdateConfig.cs, and install that release by hand once.
- **Testing updates:** the `EXLIBRIS_UPDATE_FEED` environment variable points the app at another
  update file (plain http:// only on this PC); signatures are still checked. Setup's `/DIR=` installs
  a test copy elsewhere.
- **Size:** the app references only `Microsoft.WindowsAppSDK.WinUI`, not the whole Windows App SDK
  bundle (its AI, ML, Search and Widgets parts were ~50 MB unused), and Release builds are trimmed
  (`TrimMode` partial, in ExLibris.App.csproj): .NET's own libraries lose what the app never calls,
  while Ex Libris's code (JSON read by reflection) and the Windows interop libraries (WinRT.Runtime,
  Microsoft.WinUI: handing lists to WinUI crashes without them) stay whole. About 97 MB installed,
  a 23.5 MB installer. Trimming problems show only when the app runs, so after changing these
  settings or adding a library, try every page, playback, the reader and Check for Updates in a
  published build; unhandled errors are logged with where they happened.
- **Not code-signed:** a downloaded installer gets Windows' "unrecognised app" warning (More info >
  Run anyway). In-app updates don't, as the app downloads them itself. A code-signing certificate
  would remove the warning.

An MSIX or the Microsoft Store are options later.
