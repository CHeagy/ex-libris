#if os(macOS)
import AppKit
import SwiftUI

@MainActor
enum MacVolume {
    static let step: Float = 0.05

    static func change(_ direction: Float) {
        let player = PlayerManager.shared
        player.changeVolume(by: step * direction)
        announce("Volume " + player.volumeText)
    }

    static func announce(_ text: String) {
        guard let element = NSApp.keyWindow ?? NSApp.mainWindow else { return }
        NSAccessibility.post(element: element, notification: .announcementRequested, userInfo: [
            .announcement: text,
            .priority: NSAccessibilityPriorityLevel.high.rawValue,
        ])
    }

    static func symbol(volume: Float, muted: Bool) -> String {
        if muted || volume == 0 { return "speaker.slash.fill" }
        switch volume {
        case ..<0.34: return "speaker.wave.1.fill"
        case ..<0.67: return "speaker.wave.2.fill"
        default: return "speaker.wave.3.fill"
        }
    }
}

struct VolumeButton: View {
    @Environment(PlayerManager.self) private var player
    @State private var isOpen = false

    var body: some View {
        Button { isOpen.toggle() } label: {
            Image(systemName: MacVolume.symbol(volume: player.volume, muted: player.isMuted))
                .frame(width: 22, alignment: .leading)
        }
        .buttonStyle(.plain)
        .help("Volume")
        .accessibilityLabel("Volume")
        .accessibilityValue(player.volumeText)
        .popover(isPresented: $isOpen, arrowEdge: .top) { VolumePanel() }
    }
}

private struct VolumePanel: View {
    @Environment(PlayerManager.self) private var player
    @FocusState private var sliderFocused: Bool

    var body: some View {
        HStack(spacing: 10) {
            Button { player.toggleMute() } label: {
                Image(systemName: player.isMuted ? "speaker.slash.fill" : "speaker.fill")
                    .frame(width: 18)
            }
            .buttonStyle(.plain)
            .help(player.isMuted ? "Unmute" : "Mute")
            .accessibilityLabel(player.isMuted ? "Unmute" : "Mute")

            Slider(value: Binding(get: { Double(player.volume * 100) }, set: { player.setVolume(Float($0) / 100) }),
                   in: 0...100, step: 1)
                .frame(width: 150)
                .opacity(player.isMuted ? 0.5 : 1)
                .focused($sliderFocused)
                .accessibilityLabel("Volume")
                .accessibilityValue(player.volumeText)

            Text(player.volumeText)
                .font(.caption.monospacedDigit())
                .foregroundStyle(.secondary)
                .frame(width: 44, alignment: .trailing)
                .accessibilityHidden(true)
        }
        .padding(12)
        .onAppear { sliderFocused = true }
    }
}
#endif
