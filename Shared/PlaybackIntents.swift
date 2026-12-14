import AppIntents
import Foundation

struct TogglePlaybackIntent: AudioPlaybackIntent, LiveActivityIntent {
    static let title: LocalizedStringResource = "Play or Pause"
    static let isDiscoverable = false

    @MainActor
    func perform() async throws -> some IntentResult {
        #if !WIDGET_EXTENSION
        let shown = SharedStore.load()
        let player = PlayerManager.shared
        if player.current != nil {
            player.togglePlayPause()
        } else if let shown, !shown.isPlaying {
            await player.play(itemId: shown.itemId, episodeId: shown.episodeId)
        }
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
