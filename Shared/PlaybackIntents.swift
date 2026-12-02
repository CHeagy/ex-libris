import AppIntents
import Foundation

// Buttons in the widgets and the Live Activity. They're audio-playback and Live Activity intents,
// so iOS runs them in the app (starting it in the background if needed), never in the widget
// extension, and lets them start a Live Activity from the background. The extension only needs
// the types, so its copy of `perform` does nothing.

struct TogglePlaybackIntent: AudioPlaybackIntent, LiveActivityIntent {
    static let title: LocalizedStringResource = "Play or Pause"
    static let isDiscoverable = false

    @MainActor
    func perform() async throws -> some IntentResult {
        #if !WIDGET_EXTENSION
        // Read what the widget showed before the player starts up (starting marks it paused).
        let shown = SharedStore.load()
        let player = PlayerManager.shared
        if player.current != nil {
            player.togglePlayPause()
        } else if let shown, !shown.isPlaying {
            // The app was closed since: start what the widget shows.
            await player.play(itemId: shown.itemId, episodeId: shown.episodeId)
        }
        // Otherwise the widget showed a pause button for playback that had already stopped
        // (the app was closed while playing): starting up has marked it paused, which is all
        // that pressing pause should do.
        #endif
        return .result()
    }
}

struct SkipBackwardIntent: AudioPlaybackIntent, LiveActivityIntent {
    static let title: LocalizedStringResource = "Skip Back"
    static let isDiscoverable = false

    @MainActor
    func perform() async throws -> some IntentResult {
        #if !WIDGET_EXTENSION
        PlayerManager.shared.skipBackward()
        #endif
        return .result()
    }
}

struct SkipForwardIntent: AudioPlaybackIntent, LiveActivityIntent {
    static let title: LocalizedStringResource = "Skip Forward"
    static let isDiscoverable = false

    @MainActor
    func perform() async throws -> some IntentResult {
        #if !WIDGET_EXTENSION
        PlayerManager.shared.skipForward()
        #endif
        return .result()
    }
}
