# Ex Libris: a personal iOS, CarPlay and Mac client for Audiobookshelf

A native SwiftUI app for a self-hosted Audiobookshelf server (tested with server 2.38).
It streams books and podcast episodes, syncs progress both ways with the server, and has a full CarPlay interface. A native Mac app shares the same code.

## Features

**iPhone**
- Sign in with username and password. Uses the server's JWT access and refresh tokens, stored in the Keychain and refreshed automatically.
- Home: the server's personalized rows (Continue Listening, Recently Added, Discover, Listen Again, newest episodes).
- Library: switch between **Books**, **Series**, **Authors** and **Lists** at the top of the screen.
  - Books: paged grid, sort by title, author, date added or length, server-side search, and a picker when you have more than one library.
  - Filter books by progress (in progress, not started, finished), genre or narrator from the filter button. Genres stored as one string ("Action & Adventure, Fantasy") are split into single genres. Tap a filter above the list to remove it.
  - Series: each series with its first covers fanned out, its book count and how many you've finished.
  - Authors: every author with their photo (or initials) and book count.
  - Lists: the library's **collections** (shared with everyone who can see the library) and your playlists. Each page has a Play button that starts the first unfinished item. Accounts with the "update" permission can start a collection, or add and remove books, from any book's menu with **Add to Collection**. On a collection's page they can edit its name and description and drag books into a new order (on the iPhone, tap Edit first); accounts with the "delete" permission can delete it.
  - Playlists are your own. Start one, or add and remove items, from any book's or episode's menu with **Add to Playlist** (choose a playlist again to take the item out). On a playlist's page, swipe an item to remove it, drag to reorder (on the iPhone, tap Edit first), and rename or delete the playlist from the … menu. Removing the last item deletes the playlist, as on the server. In podcast libraries, playlists hold episodes.
  - Podcast libraries show Podcasts and Lists only (podcasts can't be in collections).
- Item page: cover, author, narrator, series, description, your bookmarks, a chapter list you can tap to jump to, mark finished or unfinished, and podcast episode lists.
- Player: per-chapter scrubber, time left in the book, ±skip, previous/next chapter, speed from 0.75× to 2×, sleep timer (minutes or end of chapter), and AirPlay/Bluetooth output picker.
- **Bookmarks:** tap the bookmark button on the Now Playing screen to save the moment. It's named after the chapter; tap Rename on the confirmation that pops up to give it a note. Press and hold the button, or tap the chapter name, to see the book's bookmarks next to its chapters. Tap one to jump there; swipe to rename or delete. Bookmarks are stored on your Audiobookshelf server, so they also show in the web app. Ones made offline are sent when you're back online. Podcast episodes can't have bookmarks, because the server stores them per book.
- **App icon:** Light (the default), With Name, Dark, or Automatic, which follows the Home Screen's light or dark mode on iOS 18 and later (Settings → App Icon).
- Background audio, lock-screen and Control Center controls, headphone buttons, and recovery after phone-call interruptions.
- Progress syncs to the server every 15 s while playing, plus on pause, on backgrounding and when playback stops. Listening time shows up in your Audiobookshelf stats.
- **Live updates:** while the app is open it keeps the server's live connection (the one the web app uses), so changes made elsewhere show up without refreshing: listening and reading progress from your other devices (a paused book here moves to where you got to), bookmarks, edited or new books and covers, collections, playlists and libraries. It reconnects by itself after losing the connection and catches up on what it missed.
- **Offline downloads:** download books or podcast episodes from the item page or a long-press menu. Downloaded titles get a checkmark on their cover. Manage them under Settings → Downloads → Downloaded Titles. When you're offline, Home shows a Downloaded row. Downloads keep going when the app is closed and wait for Wi-Fi unless you allow cellular (Settings → Downloads). Downloaded items always play from the phone. With no connection, progress is saved on the phone and sent to the server once you're back online, unless the server already has a newer position from another device.
- **Shortcuts:** long-press any book, episode, download or the mini player to Play (or Read, for e-books), View Book, View Author, View Series, Add to Playlist, Download or Remove, Mark as Finished, Hide from Continue Listening, or Reset Progress. Hiding takes a started book off Continue Listening on Home, in CarPlay and for Siri without touching its progress; it comes back once you listen to it again. The Now Playing screen has the same options in its "…" menu, and tapping the title or author there opens their page.
- **Author and series pages:** an author's photo, bio and books, and a series' books in reading order. On a book's page, tap the author or series name to open them.
- **E-books (EPUB and PDF):** books with an e-book file get a Read button on their page (it's the main button for books with no audio). EPUBs open in a paginated reader: swipe or tap the edges to turn pages, tap the middle for the controls, the contents list and the appearance settings (Automatic, Light, Sepia or Dark, and the text size). On the Mac, the arrow keys turn pages too. PDFs open in a scrolling page view. The file is saved on the device the first time it's opened, so it can be read offline afterwards; books with no audio also have a Download button. Saved e-books are listed with downloads (Settings → Downloads → Downloaded Titles, and Home's Downloaded row when you're offline), where you can remove them; your place is kept. Your place is synced with the server, so it matches the Audiobookshelf web reader, and covers show how far you've read.
- **Editing books** (accounts allowed to update items): tap Edit on a book's page to change its title, subtitle, authors, narrators, series and number, genres, tags, year, publisher, description, ISBN, ASIN, language, and the explicit and abridged flags. Match looks the book up with a metadata provider (Audible, Google Books, Open Library…) and fills in what you choose to keep. Change Cover searches providers for covers or takes a picture's web address (accounts allowed to upload).
- **Appearance:** System, Light or Dark (Settings → Appearance).
- **Account:** change your password under Settings → Account. Other devices signed in to your account have to sign in again afterwards.
- **Administration** (admin and root accounts, Settings → Account → Administration):
  - **Libraries:** scan for new or changed files, or force a full re-scan.
  - **Users:** add users, change type, permissions or password, disable or delete accounts. Library and tag restrictions stay in the web app.
  - **Listening Sessions:** every user's sessions, newest first, filterable by user. Delete stray ones; this removes their time from stats but leaves book progress alone.
  - **Backups:** back up now, see and delete backups. Restore and download them from the web app.
- **Widgets and Live Activity (iPhone):** a Now Playing widget for the Home Screen (small and medium) and Lock Screen (rectangular, circular, inline) with the cover, time left and a play/pause button (the medium one also skips back). While a book plays, a Live Activity shows it on the Lock Screen and in the Dynamic Island: cover, chapter, a progress bar and countdown that run on their own, the sleep timer, and play/pause. Paused, it stays with a play button and is closed after 30 minutes the next time you open the app. Turn Live Activities off in iOS Settings → Ex Libris.
- **Listening stats:** today, the last 7 days, all time and your current streak, a bar chart of the last 30 days, and the books you've spent the most time on. They're your own (each account sees only its own) and come from the server's record of your listening. On the iPhone it's in Settings; on the Mac, in the account panel at the bottom of the sidebar or the Window menu.
- **Rewind after pausing:** after a pause of an hour or more, playback backs up 15 seconds when you resume (shorter pauses carry on from the same spot). It stops at the start of the current chapter. You can turn it off in Settings → Playback.
- **Chapter progress on the lock screen and in CarPlay:** the scrubber covers the current chapter instead of the whole book, so it's usable on long books. You can switch back in Settings → Playback.
- **Siri and Shortcuts:** "Resume my book in Ex Libris", "Continue listening in Ex Libris", or "Play ‹book› in Ex Libris". Siri knows the names of books you have in progress and books you've downloaded. Playback starts without opening the app. For hands-free use in the car, add a Shortcuts automation: **When CarPlay connects → Resume Listening**.

**CarPlay**
- Tabs: **Continue** (everything in progress, across libraries; with no signal it lists your downloaded titles instead), **Recent** (newest additions per library), **Library** (alphabetical; podcasts open an episode list).
- Rows show cover art, a progress ring and the item that's playing now.
- Now Playing screen: skip buttons, a speed button, a **bookmark** button (it lights up for a moment to confirm), and a **Chapters** button that lists the book's bookmarks and chapters.
- Settings → CarPlay turns it off. The app still shows on the car's screen (iOS decides that) but only says it's turned off.

**Mac**
- One window with a sidebar (Home, then Books, Series, Authors and Lists) and a player bar along the bottom: chapter scrubber, skip and chapter buttons, speed, sleep timer, chapters list and AirPlay output. Click the cover or title to open the full Now Playing sheet.
- Settings (⌘,) has the same options as on the iPhone. Downloaded Titles opens as a popover.
- The account button at the bottom of the sidebar shows who's signed in. Click it for Change Password, Administration (opens its own window), Settings and Sign Out.
- Right-click any title for the same shortcuts as a long-press on the iPhone.
- Bookmarks: the bookmark button in the player bar adds one (⌘B or **Controls → Add Bookmark** too). Its menu and the chapters button open the list. Right-click a bookmark to rename or delete it.
- App icon: Settings → App Icon changes the Dock icon while Ex Libris is open. macOS doesn't let apps change their icon in Finder, so that one stays Light.
- Keyboard: Space plays and pauses (except while typing), ⌘B adds a bookmark, ⌘← / ⌘→ skip, ⌥⌘← / ⌥⌘→ change chapter, ⌘1 to ⌘5 switch between Home, Books, Series, Authors and Lists, ⌘[ goes back, ⌘L opens Now Playing. Everything is also in the **Controls** and **Go** menus. Media keys, AirPods and Control Center work too.
- Downloads, offline progress, rewind after pausing and the Siri/Shortcuts actions all work the same as on the iPhone. When you quit, the app saves your position first.
- The Mac app has its own sign-in and its own downloads. Listening progress syncs through the server, so you can switch devices mid-book.

## Getting it running

1. **Install Xcode** (16 or newer) from the Mac App Store. This Mac doesn't have it yet. Then run:
   ```bash
   sudo xcode-select -s /Applications/Xcode.app
   ```
2. Open `ExLibris.xcodeproj`.
3. The project signs with the paid developer team 45A9XWT5JD (set in `project.yml`). Both apps use the bundle ID `in.lyfa.exlibris`, so they are one App Store Connect record (SKU `EXLIBRIS`) with Universal Purchase.
4. Choose an iPhone simulator and press **Run**. Sign in with your server address, username and password.

### Run the Mac app
Choose the **ExLibrisMac** scheme and **My Mac**, then press Run. From the command line:
```bash
xcodebuild -project ExLibris.xcodeproj -scheme ExLibrisMac -destination 'platform=macOS' -derivedDataPath build/mac build
```
The app lands in `build/mac/Build/Products/Debug/Ex Libris.app`. Drag it into Applications to keep it. The app is sandboxed, so its downloads and cache stay in its own container.

### Test CarPlay in the simulator
With the app running in the iOS Simulator, choose **I/O → External Displays → CarPlay**. Ex Libris appears on the CarPlay home screen.

### Put it on your iPhone
Plug in the phone, select it as the run destination, and press Run.
Builds are signed with the paid developer account, so an installed build keeps working for a year (the free account's 7-day limit no longer applies). TestFlight is the other way to install it. The Mac app is installed from its download and then updates itself (see Release).

### Release
On the Mac, from the repository root, run `scripts/release.sh --notes "What's new"`. `--ios` or `--mac` releases just one app, and `--dry-run` archives without uploading or notarizing.

- **iPhone:** the script archives the app and uploads it to TestFlight.
- **Mac:** the Mac app is a direct download that updates itself through [Sparkle](https://sparkle-project.org), not TestFlight. The script:
  - signs it with the Developer ID Application certificate (it must be in the login keychain, not cloud-managed);
  - has Apple notarize it;
  - writes `ExLibris-<version>-<build>.zip` and a signed `appcast.xml` to `build/release/<build>/upload/mac/`. Your `--notes` text becomes the update's notes.

  With `EXLIBRIS_UPDATES_HOST` set to the server's ssh address (for example `you@lyfa.in`), the script then publishes them: `scripts/publish-mac.sh <build>` copies the zip, then `appcast.xml`, with scp into `/var/www/lyfa.in/updates/exlibris/mac/`, and checks that the site serves them. Without it, copy the two files there yourself, the zip first. `publish-mac.sh` can also be run on its own to publish a build that's already made. Installed copies check https://lyfa.in/updates/exlibris/mac/appcast.xml once a day, and at once with **Ex Libris → Check for Updates…** or **Settings → Updates**. Sparkle installs an update only if it is signed with the release key and with the same Developer ID.
- **Mac release key:** an EdDSA key in this Mac's login keychain, under the account `exlibris`, made once with Sparkle's `generate_keys --account exlibris`. Its public half is `SUPublicEDKey` in `ExLibrisMac/Info.plist`. It is never in the repository. If it's lost, make a new one, put its public half in Info.plist, and install that release by hand once.
- **Testing an update:** start the app with `EXLIBRIS_UPDATE_FEED` set to another appcast, for example `open -n --env EXLIBRIS_UPDATE_FEED=http://127.0.0.1:8765/appcast.xml "/Applications/Ex Libris.app"`. The update must still be signed with the release key and the same Developer ID.

- **Download page:** https://lyfa.in/exlibris/ (source in `site/exlibris/`) offers the newest Mac and Windows downloads, which it reads from the update files when it loads, so publishing an update is enough. Publish the page itself again with `scripts/publish-site.sh` only when it changes.

The script needs an App Store Connect API key, which uploads to TestFlight and notarizes the Mac app:

- Put the `.p8` file in `~/.appstoreconnect/private_keys/`.
- Set `ASC_KEY_ID` and `ASC_ISSUER_ID` in your shell profile. `scripts/release.sh --help` explains them.

Each release needs a new commit, because the build number is the commit count. The script refuses to run:

- with uncommitted changes;
- if App Store Connect already has that build number (for the iPhone);
- if the published appcast already has it (for the Mac).

### CarPlay in your real car
Apple has granted the CarPlay Audio entitlement, and every build (simulator, iPhone and TestFlight) includes it, so Ex Libris appears on the car's CarPlay screen.
If Xcode reports that the provisioning profile doesn't include `com.apple.developer.carplay-audio`, turn on **CarPlay Audio App** for the `in.lyfa.exlibris` App ID under Certificates, Identifiers & Profiles → Identifiers → Additional Capabilities, then build again so Xcode fetches a new profile.

## Notes
- **HTTP:** many self-hosted servers answer only on plain HTTP, so `Info.plist` allows insecure loads. The sign-in screen warns when a server address starts with `http://`.
- **Streaming:** audio comes from the server's per-session stream (`/public/session/:id/track/:n`), so streams keep working after the 1-hour access token rotates. If the server restarts mid-listen, the app opens a new session at the same position.
- **Version numbers:** the version (now 1.4) is `MARKETING_VERSION` in `project.yml`; raise it for each release. The build number is set automatically to the git commit count by `scripts/set-build-number.sh`, so every build is numbered. Settings shows both, for example "1.4 (42)".
- **App icons:** the artwork is in `Design/AppIcons` (`light.png`, `named.png`, `dark.png`). After changing it, run `swift scripts/make-icons.swift` from the repository root. It rebuilds the iPhone icon sets (the default plus the alternates), the Mac icon at every size, and the pictures used by the icon picker.
- **Project file:** `ExLibris.xcodeproj` is generated from `project.yml` by [XcodeGen](https://github.com/yonaskolb/XcodeGen) (`brew install xcodegen`). If you add files outside Xcode, run `xcodegen generate`.

## Code map
| Path | What it does |
|---|---|
| `ExLibris/API/APIClient.swift` | REST calls, login and token refresh |
| `ExLibris/API/Models.swift` | Codable models (tolerant of odd items) |
| `ExLibris/API/EditAPI.swift` | Book editing, Match and cover search calls |
| `ExLibris/API/ImageCache.swift` | Authenticated cover loading with memory and disk cache |
| `ExLibris/App/AppModel.swift` | Sign-in state, libraries, progress (shared by phone and CarPlay) |
| `ExLibris/App/Bookmarks.swift` | Bookmarks: server calls, and changes kept on the device until they're sent |
| `ExLibris/App/LiveUpdates.swift` | The server's live connection (Socket.IO over a WebSocket) and what each event refreshes |
| `ExLibris/App/Playlists.swift` | Your playlists in the selected library, the Add to Playlist menu and the New Playlist prompt |
| `ExLibris/App/AppIcon.swift` | App icon choices and the picker in Settings |
| `ExLibris/Player/PlayerManager.swift` | AVPlayer, multi-file books, Now Playing info, remote commands, sync, sleep timer |
| `ExLibris/CarPlay/CarPlaySceneDelegate.swift` | CarPlay scene and templates |
| `ExLibris/Views/*` | SwiftUI screens (shared by iPhone and Mac); `EditItemView.swift` is the book editor |
| `ExLibris/Reader/*` | E-book reading: `EbookStore.swift` saves files and syncs your place, `EbookReaderView.swift` shows EPUBs and PDFs |
| `ExLibris/Reader/Web/*` | The EPUB reader page, with [epub.js](https://github.com/futurepress/epub.js) 0.3.93 (BSD 2-clause) and [JSZip](https://github.com/Stuk/jszip) 3.10.2 (MIT); their licenses are alongside |
| `ExLibris/Mac/*` | Mac app entry point, window layout, player bar and menu commands |
| `ExLibris/App/Platform.swift` | Small iPhone/Mac differences (images, toolbar placements, device name) |
