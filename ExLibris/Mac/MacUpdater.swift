#if os(macOS)
import Combine
import Sparkle
import SwiftUI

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
        if controller.updater.automaticallyChecksForUpdates {
            controller.updater.checkForUpdatesInBackground()
        }
    }

    func checkForUpdates() { controller.checkForUpdates(nil) }
}

private final class FeedOverride: NSObject, SPUUpdaterDelegate {
    func feedURLString(for updater: SPUUpdater) -> String? {
        ProcessInfo.processInfo.environment["EXLIBRIS_UPDATE_FEED"]
    }
}

struct UpdateCommands: Commands {
    @ObservedObject private var updater = MacUpdater.shared

    var body: some Commands {
        CommandGroup(after: .appInfo) {
            Button("Check for Updates…") { updater.checkForUpdates() }
                .disabled(!updater.canCheckForUpdates)
        }
    }
}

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
