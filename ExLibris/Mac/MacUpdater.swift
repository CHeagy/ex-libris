#if os(macOS)
import Combine
import Sparkle
import SwiftUI

/// In-app updates for the directly distributed Mac app, through Sparkle.
///
/// Sparkle reads the update list (SUFeedURL in ExLibrisMac/Info.plist,
/// https://lyfa.in/updates/exlibris/mac/appcast.xml), offers a newer build, and checks that the
/// download is signed with the release key (SUPublicEDKey) and by our Developer ID before it
/// replaces the app and reopens it. scripts/release.sh makes and signs the update.
@MainActor
final class MacUpdater: ObservableObject {
    static let shared = MacUpdater()

    let controller: SPUStandardUpdaterController
    @Published private(set) var canCheckForUpdates = false
    private let delegate = FeedOverride()

    var updater: SPUUpdater { controller.updater }

    private init() {
        controller = SPUStandardUpdaterController(startingUpdater: true, updaterDelegate: delegate, userDriverDelegate: nil)
        controller.updater.publisher(for: \.canCheckForUpdates).assign(to: &$canCheckForUpdates)
    }

    func checkForUpdates() { controller.checkForUpdates(nil) }
}

/// For testing: the EXLIBRIS_UPDATE_FEED environment variable points the app at another appcast
/// (`open -n --env EXLIBRIS_UPDATE_FEED=http://127.0.0.1:8765/appcast.xml "/Applications/Ex Libris.app"`).
/// Updates from it must still be signed with the release key and our Developer ID.
private final class FeedOverride: NSObject, SPUUpdaterDelegate {
    func feedURLString(for updater: SPUUpdater) -> String? {
        ProcessInfo.processInfo.environment["EXLIBRIS_UPDATE_FEED"]
    }
}

/// "Check for Updates…" in the Ex Libris menu, below About.
struct UpdateCommands: Commands {
    @ObservedObject private var updater = MacUpdater.shared

    var body: some Commands {
        CommandGroup(after: .appInfo) {
            Button("Check for Updates…") { updater.checkForUpdates() }
                .disabled(!updater.canCheckForUpdates)
        }
    }
}

/// The Updates section of Settings.
struct UpdateSettingsSection: View {
    @ObservedObject private var updater = MacUpdater.shared
    @State private var automatic = MacUpdater.shared.updater.automaticallyChecksForUpdates
    @State private var lastCheck = MacUpdater.shared.updater.lastUpdateCheckDate

    var body: some View {
        Section {
            Toggle("Check for Updates Automatically", isOn: $automatic)
                .onChange(of: automatic) { updater.updater.automaticallyChecksForUpdates = automatic }
            HStack {
                Text(lastCheckText).foregroundStyle(.secondary)
                Spacer()
                Button("Check Now") { updater.checkForUpdates() }
                    .disabled(!updater.canCheckForUpdates)
            }
        } header: {
            Text("Updates")
        } footer: {
            Text("Ex Libris looks for a new version once a day and asks before installing it.")
        }
        .onReceive(updater.$canCheckForUpdates) { _ in
            lastCheck = updater.updater.lastUpdateCheckDate
        }
    }

    private var lastCheckText: String {
        guard let lastCheck else { return "Not checked yet" }
        return "Last checked \(lastCheck.formatted(.relative(presentation: .named)))"
    }
}
#endif
