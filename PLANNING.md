# Planning

Work that is planned but not started. Move an item out of here when it ships.

## All apps

### Home page title

The Home page is titled with the selected library's name, so a library named "Books" reads as the Books page while
Home is selected in the sidebar. The library switcher beside the title appears only when the server has more than
one library.

- Chosen: "Home", with the library name as smaller secondary text below it.
- Windows: done. `LibraryName` in `Windows/ExLibris.App/ViewModels/HomeViewModel.cs`, shown in `HomePage.xaml`.
- iPhone and Mac: `.navigationTitle(model.selectedLibrary?.name ?? "Home")` in `ExLibris/Views/HomeView.swift`
  (one view for both).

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
