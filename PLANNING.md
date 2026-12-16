# Planning

Work that is planned but not started. Move an item out of here when it ships.

## Mac: match the Windows app

Features the Windows app has and the Mac app doesn't. The Windows docs pages (site/exlibris/docs/) describe each one
as Windows does it; match them unless a note says otherwise, and add each to the Mac docs pages when it ships.

### exlibris:// links

Windows: docs/shortcut-links.html, `Windows/ExLibris.Core/Storage/LaunchAction.cs`. Links for Shortcuts, scripts,
Stream Deck and Raycast or Alfred.

- The same commands and arguments: play, pause, play-pause, back[/seconds], forward[/seconds], previous-chapter,
  next-chapter, sleep/minutes, sleep/end-of-chapter, sleep/off, speed/rate, speed/faster, speed/slower,
  volume/level, volume/up, volume/down, mute, play/BOOK-ID, play/PODCAST-ID/EPISODE-ID, book/BOOK-ID,
  mini-player, open.
- Commands other than open and book run without bringing the window forward. If Ex Libris isn't running, it starts
  without a window (or in the menu bar, once that exists), then runs the command.
- Signed out: the sign-in window opens and the command doesn't run. Unknown commands and out-of-range arguments are
  ignored.
- Copy Shortcut Link in a book's context menu, as on Windows.

Mac notes: `CFBundleURLTypes` in `ExLibrisMac/Info.plist` and `.onOpenURL` / `NSAppleEventManager`; parse with
the same rules as `LaunchAction.cs`. Document on docs/shortcut-links.html with a Mac section (`open exlibris://pause`
in Terminal, Shortcuts' Open URLs action), not a second page.

### Menu bar item

Windows: the notification area icon (docs/desktop-integration.html#notification-area).

- A menu bar icon with the loaded book's title (not selectable), Play/Pause (Resume Listening when nothing is
  loaded), Back, Forward, Mini Player, Open Ex Libris and Quit Ex Libris.
- Shown while Ex Libris runs with no window open: after closing the main window while a book plays, and when it
  was started at login or by an exlibris:// link. Closing the main window otherwise leaves the app running as Mac
  apps do; no setting to quit on close.

Mac notes: `MenuBarExtra` (macOS 13+) with `isInserted` bound to the "no window open" state.

### Dock menu

Windows: the taskbar jump list.

- Right-clicking the Dock icon lists recently played books under Continue Listening; choosing one plays it.
- Play/Pause, Skip Back, Skip Forward and Next Chapter while a book is loaded.

Mac notes: `NSApplicationDelegate.applicationDockMenu(_:)`; reuse the list behind Resume Listening
(`RecentListening`).

### Notifications

Windows: docs/desktop-integration.html#notifications. Each with its own switch in a new Settings › Notifications
section; none shown while an Ex Libris window is in front.

- Downloaded: a download finished. Play button; clicking opens the book.
- Couldn't download: a download failed. Clicking opens Downloads.
- Sleep timer: playback pauses in a minute. 15 More Minutes and Turn Off Timer buttons. Removed when the timer
  changes.
- Finished the book / Finished the episode: played to the end. Clicking opens the book.

Mac notes: `UNUserNotificationCenter` with categories for the buttons; ask for permission the first time a
notification would be shown, not at launch.

### Open at login

Windows: Settings › Playback › Start when you sign in to Windows.

- Settings › Playback › Open at Login. Off by default. Starts with no window, in the menu bar.
- Follows System Settings › General › Login Items if changed there.

Mac notes: `SMAppService.mainApp`; read its status rather than storing a copy of the setting.

### Shortcuts actions

The iPhone app has Play or Pause, Skip Back and Skip Forward (`Shared/PlaybackIntents.swift`); the Mac target
doesn't include that file. Those intents are built for the iPhone widget and Live Activity buttons
(`LiveActivityIntent`, `SharedStore`, `isDiscoverable = false`), so Mac versions next to ListeningIntents.swift,
discoverable and acting on `PlayerManager` directly, may be simpler than sharing the file. Add them to
docs/mac-shortcuts-actions.html.
