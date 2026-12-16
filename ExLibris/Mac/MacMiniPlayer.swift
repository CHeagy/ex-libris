#if os(macOS)
import AppKit
import SwiftUI

@MainActor
final class MiniPlayerWindow: NSObject, NSWindowDelegate {
    static let shared = MiniPlayerWindow()

    private var panel: NSPanel?
    private var isClosing = false

    var isOpen: Bool { panel?.isVisible == true }

    func toggle() {
        if isOpen { close() } else { open() }
    }

    func open() {
        guard PlayerManager.shared.current != nil else { return }
        let panel = panel ?? makePanel()
        self.panel = panel
        let main = mainWindow
        panel.makeKeyAndOrderFront(nil)
        if let main, main.isVisible, !main.isMiniaturized { main.miniaturize(nil) }
    }

    func close() {
        guard let panel, panel.isVisible else { return }
        isClosing = true
        panel.close()
        isClosing = false
        showMainWindow()
    }

    func windowWillClose(_ notification: Notification) {
        if !isClosing { showMainWindow() }
    }

    private var mainWindow: NSWindow? {
        NSApp.windows.first { $0.identifier?.rawValue.hasPrefix("main") == true }
    }

    private func showMainWindow() {
        guard let main = mainWindow else { return }
        if main.isMiniaturized { main.deminiaturize(nil) }
        main.makeKeyAndOrderFront(nil)
        NSApp.activate()
    }

    private func makePanel() -> NSPanel {
        let content = NSHostingView(rootView: MiniPlayerView().appEnvironment())
        content.safeAreaRegions = []
        let panel = NSPanel(contentRect: NSRect(origin: .zero, size: content.fittingSize),
                            styleMask: [.titled, .closable, .fullSizeContentView],
                            backing: .buffered, defer: false)
        panel.title = "Mini Player"
        panel.titleVisibility = .hidden
        panel.titlebarAppearsTransparent = true
        panel.isMovableByWindowBackground = true
        panel.level = .floating
        panel.hidesOnDeactivate = false
        panel.isReleasedWhenClosed = false
        panel.isExcludedFromWindowsMenu = true
        panel.collectionBehavior = [.fullScreenAuxiliary, .moveToActiveSpace]
        for button in [NSWindow.ButtonType.closeButton, .miniaturizeButton, .zoomButton] {
            panel.standardWindowButton(button)?.isHidden = true
        }
        panel.contentView = content
        panel.delegate = self
        if !panel.setFrameUsingName("MiniPlayer"), let screen = NSScreen.main?.visibleFrame {
            let size = panel.frame.size
            panel.setFrameOrigin(NSPoint(x: screen.maxX - size.width - 20, y: screen.minY + 20))
        }
        let top = panel.frame.maxY
        panel.setContentSize(content.fittingSize)
        panel.setFrameTopLeftPoint(NSPoint(x: panel.frame.minX, y: top))
        panel.setFrameAutosaveName("MiniPlayer")
        return panel
    }
}

struct MiniPlayerView: View {
    @Environment(PlayerManager.self) private var player

    var body: some View {
        Group {
            if let current = player.current {
                VStack(spacing: 10) {
                    HStack(spacing: 12) {
                        CoverView(itemId: current.itemId, cornerRadius: 6)
                            .frame(width: 64, height: 64)
                            .accessibilityHidden(true)
                        VStack(alignment: .leading, spacing: 3) {
                            Text(player.title).font(.callout.weight(.semibold)).lineLimit(1)
                            Text(player.currentChapter?.title ?? player.author)
                                .font(.caption).foregroundStyle(.secondary).lineLimit(1)
                            progress
                        }
                        .frame(maxWidth: .infinity, alignment: .leading)
                    }
                    controls
                }
            } else {
                Text("Nothing playing").foregroundStyle(.secondary).frame(maxWidth: .infinity)
            }
        }
        .padding(14)
        .frame(width: 340)
        .onChange(of: player.current == nil) { _, stopped in
            if stopped { MiniPlayerWindow.shared.close() }
        }
    }

    private var progress: some View {
        let range = player.scrubRange
        let time = min(max(player.currentTime, range.lowerBound), range.upperBound)
        return VStack(spacing: 2) {
            ProgressView(value: time - range.lowerBound, total: max(range.upperBound - range.lowerBound, 1))
                .controlSize(.mini)
            HStack {
                Text((time - range.lowerBound).clock)
                Spacer()
                Text("-" + (range.upperBound - time).clock)
            }
            .font(.caption2.monospacedDigit())
            .foregroundStyle(.secondary)
        }
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(player.currentChapter == nil ? "Position" : "Position in chapter")
        .accessibilityValue("\((time - range.lowerBound).clock) of \((range.upperBound - range.lowerBound).clock)")
    }

    private var controls: some View {
        HStack(spacing: 0) {
            VolumeButton()
                .frame(width: 40, alignment: .leading)
            Spacer(minLength: 0)
            transport
            Spacer(minLength: 0)
            Button { MiniPlayerWindow.shared.close() } label: { Image(systemName: "arrow.up.left.and.arrow.down.right") }
                .help("Show Full Window")
                .accessibilityLabel("Show Full Window")
                .frame(width: 40, alignment: .trailing)
        }
        .buttonStyle(.plain)
    }

    private var transport: some View {
        HStack(spacing: 18) {
            Button { player.previousChapter() } label: { Image(systemName: "backward.end.fill") }
                .disabled(player.chapters.isEmpty)
                .help("Previous Chapter")
                .accessibilityLabel("Previous Chapter")
            Button { player.skipBackward() } label: {
                Image(systemName: "gobackward.\(Int(PlayerManager.skipBackwardInterval))")
            }
            .help("Skip Back")
            .accessibilityLabel("Skip Back")
            Button { player.togglePlayPause() } label: {
                Group {
                    if player.isBuffering {
                        ProgressView().controlSize(.small)
                    } else {
                        Image(systemName: player.isPlaying ? "pause.fill" : "play.fill").font(.title3)
                    }
                }
                .frame(width: 24, height: 24)
            }
            .help(player.isPlaying ? "Pause" : "Play")
            .accessibilityLabel(player.isPlaying ? "Pause" : "Play")
            Button { player.skipForward() } label: {
                Image(systemName: "goforward.\(Int(PlayerManager.skipForwardInterval))")
            }
            .help("Skip Forward")
            .accessibilityLabel("Skip Forward")
            Button { player.nextChapter() } label: { Image(systemName: "forward.end.fill") }
                .disabled(player.chapters.isEmpty)
                .help("Next Chapter")
                .accessibilityLabel("Next Chapter")
        }
    }
}
#endif
