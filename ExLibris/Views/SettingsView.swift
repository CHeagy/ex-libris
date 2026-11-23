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
    @State private var showDownloads = false
    @State private var showChangePassword = false
    #if os(macOS)
    @Environment(\.openWindow) private var openWindow
    #endif

    private let intervals: [Double] = [10, 15, 30, 45, 60]

    var body: some View {
        Form {
            Section("Account") {
                LabeledContent("Server", value: model.serverDisplay)
                LabeledContent("User", value: model.accountSummary)
                #if os(iOS)
                Button("Change Password") { showChangePassword = true }
                if model.isAdmin {
                    NavigationLink("Administration") { AdminHomeView() }
                }
                Button("Sign Out", role: .destructive) { confirmSignOut = true }
                #else
                HStack {
                    Button("Change Password…") { showChangePassword = true }
                    if model.isAdmin {
                        Button("Administration…") { openWindow(id: "admin") }
                    }
                    Spacer()
                    Button("Sign Out…", role: .destructive) { confirmSignOut = true }
                }
                #endif
            }

            Section {
                #if os(iOS)
                Picker("Appearance", selection: $appearance) {
                    ForEach(AppAppearance.allCases) { Text($0.label).tag($0) }
                }
                .pickerStyle(.segmented)
                .labelsHidden()
                #else
                FullWidthSegments(selection: $appearance, options: AppAppearance.allCases, label: \.label)
                #endif
            } header: {
                Text("Appearance")
            }

            Section {
                AppIconPicker()
                #if os(macOS)
                Text("Changes the icon in the Dock while Ex Libris is open. Automatic follows your Mac's light or dark mode.")
                    .font(.caption).foregroundStyle(.secondary)
                #endif
            } header: {
                Text("App Icon")
            } footer: {
                #if os(iOS)
                Text("Automatic matches your Home Screen's light or dark mode.")
                #endif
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
                #if os(iOS)
                NavigationLink {
                    DownloadsView()
                } label: {
                    LabeledContent("Downloaded Titles", value: "\(downloads.completed.count)")
                }
                #else
                // On the Mac the list opens as a popover beside the row instead of replacing Settings.
                Button { showDownloads.toggle() } label: {
                    LabeledContent("Downloaded Titles") {
                        HStack(spacing: 4) {
                            Text("\(downloads.completed.count)")
                            Image(systemName: "chevron.right").font(.caption.weight(.semibold))
                        }
                        .foregroundStyle(.secondary)
                    }
                    .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .popover(isPresented: $showDownloads, arrowEdge: .trailing) {
                    DownloadsView()
                        .frame(width: 380, height: 460)
                }
                #endif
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
                LabeledContent("Version", value: Self.versionText)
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
        .sheet(isPresented: $showChangePassword) { ChangePasswordView() }
        .confirmationDialog("Sign out of \(model.serverDisplay)?", isPresented: $confirmSignOut, titleVisibility: .visible) {
            Button("Sign Out", role: .destructive) { Task { await model.signOut() } }
        }
    }
}

private extension SettingsView {
    /// "1.1 (7)": the version, then the build number (the git commit count it was built from).
    static var versionText: String {
        let info = Bundle.main.infoDictionary
        let version = info?["CFBundleShortVersionString"] as? String ?? ""
        let build = info?["CFBundleVersion"] as? String ?? ""
        return build.isEmpty ? version : "\(version) (\(build))"
    }

    #if os(iOS)
    static let meteredLabel = "Download over Cellular"
    static let meteredFooter = "Audiobooks can be hundreds of megabytes, so downloads wait for Wi-Fi unless this is on. Applies to new downloads."
    #else
    static let meteredLabel = "Download over Personal Hotspot"
    static let meteredFooter = "Audiobooks can be hundreds of megabytes, so downloads wait when the Mac is on a phone's hotspot or another metered connection unless this is on. Applies to new downloads."
    #endif
}

#if os(macOS)
import AppKit

/// A native segmented control whose segments share the full row width.
/// (SwiftUI's segmented picker on the Mac only sizes to its labels.)
private struct FullWidthSegments<Option: Hashable>: NSViewRepresentable {
    @Binding var selection: Option
    let options: [Option]
    let label: (Option) -> String

    init(selection: Binding<Option>, options: [Option], label: KeyPath<Option, String>) {
        _selection = selection
        self.options = options
        self.label = { $0[keyPath: label] }
    }

    func makeNSView(context: Context) -> NSSegmentedControl {
        let control = NSSegmentedControl(labels: options.map(label), trackingMode: .selectOne,
                                         target: context.coordinator, action: #selector(Coordinator.changed(_:)))
        control.segmentDistribution = .fillEqually
        control.controlSize = .large
        control.setContentHuggingPriority(.defaultLow, for: .horizontal)
        control.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
        return control
    }

    func updateNSView(_ control: NSSegmentedControl, context: Context) {
        context.coordinator.parent = self
        control.selectedSegment = options.firstIndex(of: selection) ?? -1
    }

    func sizeThatFits(_ proposal: ProposedViewSize, nsView: NSSegmentedControl, context: Context) -> CGSize? {
        CGSize(width: proposal.width ?? nsView.intrinsicContentSize.width, height: nsView.intrinsicContentSize.height)
    }

    func makeCoordinator() -> Coordinator { Coordinator(parent: self) }

    final class Coordinator: NSObject {
        var parent: FullWidthSegments

        init(parent: FullWidthSegments) { self.parent = parent }

        @objc func changed(_ sender: NSSegmentedControl) {
            guard parent.options.indices.contains(sender.selectedSegment) else { return }
            parent.selection = parent.options[sender.selectedSegment]
        }
    }
}
#endif
