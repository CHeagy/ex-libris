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
