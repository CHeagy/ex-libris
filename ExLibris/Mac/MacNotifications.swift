#if os(macOS)
import AppKit
import SwiftUI
import UserNotifications

@MainActor
final class MacNotifications: NSObject, UNUserNotificationCenterDelegate {
    static let shared = MacNotifications()

    static let downloadsKey = "notifyDownloads"
    static let sleepTimerKey = "notifySleepTimer"
    static let finishedKey = "notifyFinished"
    static let sleepMoreMinutes = 15

    private static let sleepId = "sleep"
    private let center = UNUserNotificationCenter.current()

    func start() {
        UserDefaults.standard.register(defaults: [Self.downloadsKey: true, Self.sleepTimerKey: true, Self.finishedKey: true])
        center.delegate = self
        let play = UNNotificationAction(identifier: "play", title: "Play")
        let more = UNNotificationAction(identifier: "sleep-more", title: "\(Self.sleepMoreMinutes) More Minutes")
        let off = UNNotificationAction(identifier: "sleep-off", title: "Turn Off Timer")
        center.setNotificationCategories([
            UNNotificationCategory(identifier: "downloaded", actions: [play], intentIdentifiers: []),
            UNNotificationCategory(identifier: "sleep", actions: [more, off], intentIdentifiers: []),
        ])
        Task {
            if await center.notificationSettings().authorizationStatus == .notDetermined {
                _ = try? await center.requestAuthorization(options: [.alert, .sound])
            }
        }
    }

    // MARK: Events

    func downloadEnded(_ record: DownloadRecord) {
        guard UserDefaults.standard.bool(forKey: Self.downloadsKey) else { return }
        let content = UNMutableNotificationContent()
        var info: [String: String] = ["item": record.itemId]
        if let episode = record.episodeId { info["episode"] = episode }
        if record.isComplete {
            content.title = "Downloaded"
            content.subtitle = record.title
            content.body = record.podcastTitle ?? record.author ?? ""
            content.categoryIdentifier = "downloaded"
            info["action"] = "open-item"
        } else {
            content.title = "Couldn't download"
            content.subtitle = record.title
            content.body = record.errorMessage ?? ""
            info["action"] = "downloads"
        }
        content.userInfo = info
        show(content, id: "download-\(record.key)", coverFor: record.itemId)
    }

    func finished(itemId: String, episodeId: String?, title: String, author: String) {
        guard UserDefaults.standard.bool(forKey: Self.finishedKey) else { return }
        let content = UNMutableNotificationContent()
        content.title = episodeId == nil ? "Finished the book" : "Finished the episode"
        content.subtitle = title
        content.body = author
        content.userInfo = ["action": "open-item", "item": itemId]
        show(content, id: "finished-\(itemId)", coverFor: itemId)
    }

    func sleepTimerEnding(title: String, endOfChapter: Bool, itemId: String?) {
        guard UserDefaults.standard.bool(forKey: Self.sleepTimerKey) else { return }
        let content = UNMutableNotificationContent()
        content.title = "Sleep timer"
        content.body = endOfChapter
            ? "\(title) pauses at the end of this chapter, in about a minute."
            : "\(title) pauses in a minute."
        content.categoryIdentifier = "sleep"
        content.userInfo = ["action": "none"]
        show(content, id: Self.sleepId, coverFor: itemId)
    }

    func sleepTimerChanged() {
        center.removeDeliveredNotifications(withIdentifiers: [Self.sleepId])
        center.removePendingNotificationRequests(withIdentifiers: [Self.sleepId])
    }

    private func show(_ content: UNMutableNotificationContent, id: String, coverFor itemId: String?) {
        guard !NSApp.isActive else { return }
        if let itemId, let cover = Self.coverCopy(itemId: itemId),
           let attachment = try? UNNotificationAttachment(identifier: "cover", url: cover) {
            content.attachments = [attachment]
        }
        center.add(UNNotificationRequest(identifier: id, content: content, trigger: nil))
    }

    private static func coverCopy(itemId: String) -> URL? {
        let cover = DownloadManager.coverURL(itemId: itemId)
        guard FileManager.default.fileExists(atPath: cover.path) else { return nil }
        let copy = FileManager.default.temporaryDirectory.appendingPathComponent("notification-\(UUID().uuidString).jpg")
        return (try? FileManager.default.copyItem(at: cover, to: copy)) == nil ? nil : copy
    }

    // MARK: Delegate

    nonisolated func userNotificationCenter(_ center: UNUserNotificationCenter, willPresent notification: UNNotification) async -> UNNotificationPresentationOptions {
        []
    }

    nonisolated func userNotificationCenter(_ center: UNUserNotificationCenter, didReceive response: UNNotificationResponse) async {
        let info = response.notification.request.content.userInfo
        let action = response.actionIdentifier == UNNotificationDefaultActionIdentifier
            ? info["action"] as? String
            : response.actionIdentifier
        let item = info["item"] as? String
        let episode = info["episode"] as? String
        await MainActor.run { Self.act(action, item: item, episode: episode) }
    }

    private static func act(_ action: String?, item: String?, episode: String?) {
        let player = PlayerManager.shared
        switch action {
        case "play":
            guard let item else { return }
            LinkHandler.perform(.play(itemId: item, episodeId: episode))
        case "open-item":
            guard let item else { return }
            LinkHandler.perform(.showItem(item))
        case "downloads":
            MacWindows.showMain()
            MacWindows.openSettings?()
        case "sleep-more":
            player.addSleepTime(minutes: sleepMoreMinutes)
            if player.current != nil, !player.isPlaying { player.resume() }
        case "sleep-off":
            player.setSleepTimer(minutes: nil)
        default:
            break
        }
    }
}

struct NotificationSettingsSection: View {
    @AppStorage(MacNotifications.downloadsKey) private var downloads = true
    @AppStorage(MacNotifications.sleepTimerKey) private var sleepTimer = true
    @AppStorage(MacNotifications.finishedKey) private var finished = true
    @State private var allowed = true

    var body: some View {
        Section {
            Toggle("Downloads", isOn: $downloads)
            Toggle("Sleep Timer", isOn: $sleepTimer)
            Toggle("Finished Books", isOn: $finished)
            if !allowed {
                HStack {
                    Text("Turned off in System Settings").foregroundStyle(.secondary)
                    Spacer()
                    Button("Notification Settings…") {
                        if let url = URL(string: "x-apple.systempreferences:com.apple.Notifications-Settings.extension?id=in.lyfa.exlibris") {
                            NSWorkspace.shared.open(url)
                        }
                    }
                }
            }
        } header: {
            Text("Notifications")
        } footer: {
            Text("Shown only while Ex Libris isn't the app in front.")
        }
        .task { await refresh() }
        .onReceive(NotificationCenter.default.publisher(for: NSApplication.didBecomeActiveNotification)) { _ in
            Task { await refresh() }
        }
    }

    private func refresh() async {
        let status = await UNUserNotificationCenter.current().notificationSettings().authorizationStatus
        allowed = status != .denied
    }
}
#endif
