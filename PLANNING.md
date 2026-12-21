# Planning

Work that is planned but not started. Move an item out of here when it ships.

## All apps

### Home page title

The Home page is titled with the selected library's name, so a library named "Books" reads as the Books page while
Home is selected in the sidebar. The library switcher beside the title appears only when the server has more than
one library.

- Options: always "Home"; or "Home" with the library name as smaller text below it.
- Windows: `Title` in `Windows/ExLibris.App/ViewModels/HomeViewModel.cs`.
- iPhone and Mac: `.navigationTitle(model.selectedLibrary?.name ?? "Home")` in `ExLibris/Views/HomeView.swift`
  (one view for both).

### Pause when another device plays

Audiobookshelf has no command to pause other devices. Each app pauses itself when it learns that another device on
the same account has started playing.

- Signal: `user_item_progress_updated` over live updates, whose `sessionId` names the sending playback session.
  While playing, an update with a `sessionId` that is present and differs from this app's own session pauses
  playback and syncs the position. Updates without a `sessionId` (progress edits, marking finished) are ignored.
- Any book, not only the same one: one device plays at a time.
- Sync once as soon as playback starts, instead of after the first 15-second interval, so the other devices pause
  within a second or two.
- After starting or resuming, ignore other devices until the first sync has gone out and for 3 seconds after: the
  device that was playing sends one last update as it pauses, which must not pause the new one in turn.
- Setting: Pause When Another Device Plays, on by default.
- Limits: a device playing offline sends no updates; the others pause once it reconnects and syncs. Other accounts
  never pause each other.
- Windows: done. `ExLibris.Core/Playback/Handoff.cs` decides; `Player.OtherDevicePlayed` pauses.
- iPhone and Mac: `user_item_progress_updated` in `ExLibris/App/LiveUpdates.swift`; first sync in
  `ExLibris/Player/PlayerManager.swift` (`lastSync` set on load).

## Mac: match the Windows app

Features the Windows app has and the Mac app doesn't. The Windows docs pages (site/exlibris/docs/) describe each one
as Windows does it; match them unless a note says otherwise, and add each to the Mac docs pages when it ships.

### Dock menu

Windows: the taskbar jump list.

- Right-clicking the Dock icon lists recently played books under Continue Listening; choosing one plays it.
- Play/Pause, Skip Back, Skip Forward and Next Chapter while a book is loaded.

Mac notes: `NSApplicationDelegate.applicationDockMenu(_:)`; reuse the list behind Resume Listening
(`RecentListening`).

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
