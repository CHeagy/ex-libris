#if os(macOS)
import AppKit
import Observation
import SwiftUI

/// Shows the menu bar item while Ex Libris runs with no window open, so it can still be controlled
/// after its last window closes, or when it was started by an exlibris:// link.
@MainActor
@Observable
final class MenuBarState {
    static let shared = MenuBarState()
    static let enabledKey = "menuBarWhenClosed"

    static var isEnabled: Bool { UserDefaults.standard.bool(forKey: enabledKey) }

    private(set) var isShown = false
    @ObservationIgnored private var observers: [NSObjectProtocol] = []

    var binding: Binding<Bool> {
        Binding(get: { self.isShown }, set: { _ in })
    }

    func start() {
        UserDefaults.standard.register(defaults: [Self.enabledKey: true])
        let names: [Notification.Name] = [
            NSWindow.didBecomeKeyNotification, NSWindow.willCloseNotification,
            NSWindow.didMiniaturizeNotification, NSWindow.didDeminiaturizeNotification,
            NSWindow.didChangeOcclusionStateNotification,
        ]
        observers = names.map { name in
            NotificationCenter.default.addObserver(forName: name, object: nil, queue: .main) { _ in
                // A closing window is still listed until this notification returns.
                DispatchQueue.main.async { MainActor.assumeIsolated { MenuBarState.shared.update() } }
            }
        }
        update()
    }

    func update() {
        let open = !Self.isEnabled || NSApp.windows.contains { window in
            window.styleMask.contains(.titled) && (window.isVisible || window.isMiniaturized)
        }
        if isShown == open { isShown = !open }
        if open { Self.showInDock() } else if NSApp.activationPolicy() != .accessory { NSApp.setActivationPolicy(.accessory) }
    }

    static func showInDock() {
        guard NSApp.activationPolicy() != .regular else { return }
        NSApp.setActivationPolicy(.regular)
        AppIconChoice.updateDockIcon()
    }
}

struct MenuBarSettingsSection: View {
    @AppStorage(MenuBarState.enabledKey) private var enabled = true

    var body: some View {
        Section {
            Toggle("Keep Running in the Menu Bar", isOn: $enabled)
                .onChange(of: enabled) { MenuBarState.shared.update() }
        } header: {
            Text("Menu Bar")
        } footer: {
            Text("When the last window closes, Ex Libris keeps playing from the menu bar, out of the Dock. Off: it stays in the Dock.")
        }
    }
}

struct MenuBarMenu: View {
    @Environment(PlayerManager.self) private var player

    var body: some View {
        if player.current != nil {
            Text(player.title)
            Divider()
            Button(player.isPlaying ? "Pause" : "Play") { player.togglePlayPause() }
        } else {
            Button("Resume Listening") { LinkHandler.perform(.resume) }
        }
        Button("Back \(Int(PlayerManager.skipBackwardInterval)) Seconds") { player.skipBackward() }
            .disabled(player.current == nil)
        Button("Forward \(Int(PlayerManager.skipForwardInterval)) Seconds") { player.skipForward() }
            .disabled(player.current == nil)
        Divider()
        Button("Mini Player") { MiniPlayerWindow.shared.open() }
            .disabled(player.current == nil)
        Button("Open Ex Libris") { MacWindows.showMain() }
        Divider()
        Button("Quit Ex Libris") { NSApp.terminate(nil) }
    }
}
#endif
