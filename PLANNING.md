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

### Multiple accounts

Several saved sign-ins, one active at a time. Each is a user on a server; the same user on two servers, or two users
on one server, are separate accounts.

- Account menu: the other saved accounts ("Username · host"), then Add Account…. Choosing an account stops playback
  and opens that account's libraries.
- Add Account… opens the sign-in page with a Cancel button that returns to the account in use.
- Kept per account: server, user, permissions, selected library, recently played, bookmarks, saved e-books, e-book
  positions, downloads, unsent listening progress, cached server responses. Shared: every other setting.
- Downloads stay on the device for each account; the Downloads page shows only the active account's.
- Sign Out removes the account and its files except its downloads, which return when the same user on the same
  server signs in again; the next saved account opens. A token the server rejects keeps the account and its files.
- An existing sign-in becomes the first account on the first start of the new version, files and token included.
- Windows: done. `Settings` (per-account keys), `AppPaths.Account`, `AccountFiles`, `AbsClient.UseAccount`,
  `AppState.SwitchToAsync` and `BeginAddingAccountAsync`, account menu in `ShellPage.xaml.cs`; docs in
  site/exlibris/docs/settings.html#accounts.
- iPhone and Mac: the server is `UserDefaults` "serverURL" (`ExLibris/API/APIClient.swift`) and tokens are
  `Keychain` items under one key each (`ExLibris/API/Keychain.swift`); key both by account id. Sign-out is
  `AppModel.signOut()` (`ExLibris/App/AppModel.swift`). The watch and widgets read the active account only.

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
