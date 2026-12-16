#if os(macOS)
import AppKit
import SwiftUI

@main
struct ExLibrisMacApp: App {
    @NSApplicationDelegateAdaptor(MacAppDelegate.self) private var appDelegate

    var body: some Scene {
        Window("Ex Libris", id: "main") {
            RootView()
                .appEnvironment()
                .appLifecycle()
                .frame(minWidth: 780, minHeight: 520)
                .background(MainWindowHook())
        }
        .defaultSize(width: 1120, height: 780)
        .commands {
            SidebarCommands()
            NavigationCommands()
            PlaybackCommands()
            UpdateCommands()
        }

        Window("Administration", id: "admin") {
            MacAdminView()
                .appEnvironment()
                .frame(minWidth: 720, minHeight: 460)
        }
        .defaultSize(width: 900, height: 620)

        Window("Listening Stats", id: "stats") {
            NavigationStack { StatsView() }
                .appEnvironment()
                .frame(minWidth: 480, minHeight: 520)
        }
        .defaultSize(width: 640, height: 720)

        Settings {
            NavigationStack { SettingsView() }
                .appEnvironment()
                .frame(width: 520, height: 640)
        }
    }
}

final class MacAppDelegate: NSObject, NSApplicationDelegate {
    private var keyMonitor: Any?
    private var themeObserver: NSObjectProtocol?

    func applicationDidFinishLaunching(_ notification: Notification) {
        _ = DownloadManager.shared
        _ = NetworkMonitor.shared
        _ = MacUpdater.shared
        installSpaceBarShortcut()
        MacWindows.trackActivation()
        MacNotifications.shared.start()
        AppIconChoice.updateDockIcon()
        themeObserver = DistributedNotificationCenter.default().addObserver(
            forName: Notification.Name("AppleInterfaceThemeChangedNotification"), object: nil, queue: .main
        ) { _ in
            MainActor.assumeIsolated { AppIconChoice.updateDockIcon() }
        }
    }

    func application(_ application: NSApplication, open urls: [URL]) {
        for url in urls { LinkHandler.handle(url) }
    }

    func applicationDidBecomeActive(_ notification: Notification) {
        Task { @MainActor in await AppLifecycle.didBecomeActive() }
    }

    func applicationShouldTerminate(_ sender: NSApplication) -> NSApplication.TerminateReply {
        let player = PlayerManager.shared
        guard player.current != nil else { return .terminateNow }
        var replied = false
        let reply = {
            guard !replied else { return }
            replied = true
            sender.reply(toApplicationShouldTerminate: true)
        }
        Task { @MainActor in
            if player.isPlaying { player.pause() }
            await player.sync()
            reply()
        }
        Task { @MainActor in
            try? await Task.sleep(for: .seconds(3))
            reply()
        }
        return .terminateLater
    }

    private func installSpaceBarShortcut() {
        keyMonitor = NSEvent.addLocalMonitorForEvents(matching: .keyDown) { event in
            let modifiers = event.modifierFlags.intersection(.deviceIndependentFlagsMask).subtracting([.capsLock, .numericPad, .function])
            guard event.keyCode == 49, modifiers.isEmpty,
                  !(event.window?.firstResponder is NSText),
                  MainActor.assumeIsolated({ PlayerManager.shared.current != nil }) else { return event }
            MainActor.assumeIsolated { PlayerManager.shared.togglePlayPause() }
            return nil
        }
    }
}
#endif
