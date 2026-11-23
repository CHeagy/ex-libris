import SwiftUI

struct SettingsView: View {
    @Environment(AppModel.self) private var model
    @Environment(DownloadManager.self) private var downloads
    @State private var confirmRemoveAll = false
    @AppStorage("skipForward") private var skipForward: Double = 30
    @AppStorage("skipBackward") private var skipBackward: Double = 15
    @AppStorage("appearance") private var appearance: AppAppearance = .system
    @AppStorage("rewindOnResume") private var rewindOnResume = true
    @AppStorage("chapterProgressOnLockScreen") private var chapterProgressOnLockScreen = true
    @State private var confirmSignOut = false

    private let intervals: [Double] = [10, 15, 30, 45, 60]

    var body: some View {
        Form {
            Section("Account") {
                LabeledContent("Server", value: model.serverDisplay)
                LabeledContent("User", value: model.username ?? "")
                Button("Sign Out", role: .destructive) { confirmSignOut = true }
            }

            Section("Appearance") {
                Picker("Appearance", selection: $appearance) {
                    ForEach(AppAppearance.allCases) { Text($0.label).tag($0) }
                }
                .pickerStyle(.segmented)
                .labelsHidden()
            }

            Section {
                Picker("Skip forward", selection: $skipForward) {
                    ForEach(intervals, id: \.self) { Text("\(Int($0)) seconds").tag($0) }
                }
                Picker("Skip back", selection: $skipBackward) {
                    ForEach(intervals, id: \.self) { Text("\(Int($0)) seconds").tag($0) }
                }
                Toggle("Rewind After Pausing", isOn: $rewindOnResume)
                #if os(iOS)
                Toggle("Chapter Progress on Lock Screen", isOn: $chapterProgressOnLockScreen)
                #else
                Toggle("Chapter Progress in Control Center", isOn: $chapterProgressOnLockScreen)
                #endif
            } header: {
                Text("Playback")
            } footer: {
                #if os(iOS)
                Text("Skip times also apply to the lock screen, headphones and CarPlay. Rewind After Pausing backs up 5–30 seconds depending on how long you were away. Chapter Progress makes the lock screen and CarPlay scrubber cover the current chapter instead of the whole book.")
                #else
                Text("Skip times also apply to the keyboard's media keys, headphones and Control Center. Rewind After Pausing backs up 5–30 seconds depending on how long you were away. Chapter Progress makes the Control Center scrubber cover the current chapter instead of the whole book.")
                #endif
            }

            Section {
                NavigationLink {
                    DownloadsView()
                } label: {
                    LabeledContent("Downloaded Titles", value: "\(downloads.completed.count)")
                }
                Toggle(Self.meteredLabel, isOn: Binding(
                    get: { downloads.allowCellular },
                    set: { downloads.allowCellular = $0 }
                ))
                LabeledContent("Storage Used", value: ByteCountFormatter.string(fromByteCount: downloads.totalBytes, countStyle: .file))
                if !downloads.records.isEmpty {
                    Button("Remove All Downloads", role: .destructive) { confirmRemoveAll = true }
                }
            } header: {
                Text("Downloads")
            } footer: {
                Text(Self.meteredFooter)
            }

            #if os(iOS)
            Section("CarPlay") {
                Label("Connect your iPhone to CarPlay and open Ex Libris from the car's screen. Continue Listening, recently added and your library are all there. With no signal, Continue shows your downloaded titles.", systemImage: "car")
                    .font(.callout)
            }
            #endif

            Section {
                LabeledContent("Version", value: Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? "")
            }
        }
        .navigationTitle("Settings")
        #if os(macOS)
        .formStyle(.grouped)
        #endif
        .onChange(of: skipForward) { PlayerManager.shared.updateSkipIntervals() }
        .onChange(of: skipBackward) { PlayerManager.shared.updateSkipIntervals() }
        .onChange(of: chapterProgressOnLockScreen) { PlayerManager.shared.refreshNowPlayingInfo() }
        .confirmationDialog("Remove all \(downloads.records.count) downloads from this \(Device.kind)?", isPresented: $confirmRemoveAll, titleVisibility: .visible) {
            Button("Remove All Downloads", role: .destructive) { Task { await downloads.removeAll() } }
        }
        .confirmationDialog("Sign out of \(model.serverDisplay)?", isPresented: $confirmSignOut, titleVisibility: .visible) {
            Button("Sign Out", role: .destructive) { Task { await model.signOut() } }
        }
    }
}

private extension SettingsView {
    #if os(iOS)
    static let meteredLabel = "Download over Cellular"
    static let meteredFooter = "Audiobooks can be hundreds of megabytes, so downloads wait for Wi-Fi unless this is on. Applies to new downloads."
    #else
    static let meteredLabel = "Download over Personal Hotspot"
    static let meteredFooter = "Audiobooks can be hundreds of megabytes, so downloads wait when the Mac is on a phone's hotspot or another metered connection unless this is on. Applies to new downloads."
    #endif
}
