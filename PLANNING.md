# Planning

Work that is planned but not started. Move an item out of here when it ships.

## Mac

### Mini player

A small window that stays above other windows, so a book can be controlled while working in other apps. The
Windows app has one (`Windows/ExLibris.App/Services/MiniPlayer.cs` and `Controls/MiniPlayerView.xaml`); match it
so the two feel the same:

- Cover, title, chapter (or author), a progress line with elapsed and remaining time in the chapter.
- Previous chapter, skip back, play/pause, skip forward, next chapter.
- A button to go back to the full window. Opening the mini player tucks the main window away; closing the mini
  player brings it back. It closes by itself when playback stops.
- Remembers where it was put; first time, the bottom-right corner of the screen.
- Works with VoiceOver and the keyboard (the same playback shortcuts as the main window).

Mac notes: a separate `Window` scene (or an `NSPanel`) at the floating window level, not shown in the Window menu's
document list; open it from a Window ▸ Mini Player command and a button in the player bar. Apple Music uses
Option-Command-M for its mini player, so that shortcut will feel familiar.
The player bar at the bottom of the main window is already the `MiniPlayer` view (`ExLibris/Views/Components.swift`),
so give the floating window another name, such as `MiniPlayerWindow`.

### Volume control

The Mac app only follows the system volume. The Windows app has its own volume on top of the system's
(`Windows/ExLibris.App/Controls/VolumeButton.xaml`, and `Volume`, `IsMuted`, `SetVolume`, `ChangeVolume` and
`ToggleMute` in `Services/Player.cs`); match it:

- A speaker button in the player bar whose icon shows the level (muted, low, medium, high). It opens a small panel
  with a mute button and a 0–100% slider.
- The same button in the mini player.
- Keyboard: Command-Up and Command-Down change the volume by 5% (Windows uses Ctrl+Up and Ctrl+Down), and VoiceOver
  says the new level. While muted, up unmutes from the earlier level and down leaves it muted.
- The level and mute are remembered between launches (Windows saves them as `volume` and `volumeMuted`).

Mac notes: `AVPlayer.volume` and `isMuted`; store them with the other playback settings. Apple Music uses
Option-Command-Up and Option-Command-Down for volume, an alternative if Command-Up/Down are wanted elsewhere. iPhone
and iPad keep using the hardware buttons and Control Center, as other audio apps do.

### Documentation

The site's documentation section (site/exlibris/docs/, https://lyfa.in/exlibris/docs/) has Windows pages only. Add
a Mac section to docs/index.html with pages for Mac features that need reference material, in the same style as
docs/shortcut-links.html: terse reference written like a function's documentation, no "you".

- Pages matching the Windows ones where the Mac has the feature: Installation and Data, Settings, Keyboard Shortcuts,
  and Desktop Integration (menu bar, Dock menu, media keys, notifications).
- Shortcuts actions: the Shortcuts app and Siri actions in ExLibris/Intents/ListeningIntents.swift (Resume
  Listening, Play Book) and Shared/PlaybackIntents.swift, with each action's parameters and behavior.
- Keyboard shortcuts: the menu commands and playback keys.
- If the Mac app gets exlibris:// links to match Windows, document them on the existing shortcut links page with a
  Mac column or section, rather than a second page.
