import Foundation

/// Listening position saved on the phone. It's used to resume downloaded items with no connection,
/// and it holds offline progress until it can be sent to the server.
@MainActor
final class LocalProgressStore {
    static let shared = LocalProgressStore()

    struct Entry: Codable {
        let itemId: String
        let episodeId: String?
        var currentTime: Double
        var duration: Double
        /// Milliseconds since 1970, same unit as the server's `lastUpdate`.
        var updatedAt: Double
        /// True when the server hasn't seen this position yet.
        var pending: Bool
        /// Seconds listened that haven't reached the server's listening stats yet (offline, say).
        /// Optional so entries saved by earlier versions still load.
        var unsentListening: Double?
    }

    private var entries: [String: Entry]
    private let fileURL: URL
    private var isFlushing = false

    private init() {
        let dir = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
        try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        fileURL = dir.appendingPathComponent("local-progress.json")
        entries = (try? JSONDecoder().decode([String: Entry].self, from: Data(contentsOf: fileURL))) ?? [:]
    }

    func entry(itemId: String, episodeId: String?) -> Entry? {
        entries[MediaProgress.key(itemId, episodeId)]
    }

    func record(itemId: String, episodeId: String?, currentTime: Double, duration: Double, pending: Bool,
                addListening: Double = 0) {
        let key = MediaProgress.key(itemId, episodeId)
        let unsent = (entries[key]?.unsentListening ?? 0) + addListening
        entries[key] = Entry(itemId: itemId, episodeId: episodeId, currentTime: currentTime, duration: duration,
                             updatedAt: Date().timeIntervalSince1970 * 1000, pending: pending,
                             unsentListening: unsent > 0 ? unsent : nil)
        save()
    }

    /// The server now has this position and the given listening time.
    func markSynced(itemId: String, episodeId: String?, listening: Double) {
        let key = MediaProgress.key(itemId, episodeId)
        guard var entry = entries[key] else { return }
        entry.pending = false
        let left = (entry.unsentListening ?? 0) - listening
        entry.unsentListening = left > 0.5 ? left : nil
        entries[key] = entry
        save()
    }

    func remove(itemId: String, episodeId: String?) {
        entries[MediaProgress.key(itemId, episodeId)] = nil
        save()
    }

    var hasPending: Bool { entries.values.contains { $0.pending } }

    var allEntries: [Entry] { Array(entries.values) }

    /// Sends offline progress to the server, unless the server already has something newer
    /// (for example, you kept listening on another device).
    func flushPending() async {
        guard !isFlushing, hasPending, AppModel.shared.isSignedIn else { return }
        isFlushing = true
        defer { isFlushing = false }

        await AppModel.shared.refreshProgress()
        for (key, entry) in entries where entry.pending {
            if let server = AppModel.shared.serverProgress(itemId: entry.itemId, episodeId: entry.episodeId),
               (server.lastUpdate ?? 0) > entry.updatedAt {
                entries[key]?.pending = false
                continue
            }
            do {
                try await APIClient.shared.updateProgress(itemId: entry.itemId, episodeId: entry.episodeId,
                                                          currentTime: entry.currentTime, duration: entry.duration)
                entries[key]?.pending = false
            } catch {
                break // still offline; try again later
            }
        }
        save()
        await AppModel.shared.refreshProgress()
    }

    private func save() {
        guard let data = try? JSONEncoder().encode(entries) else { return }
        try? data.write(to: fileURL, options: .atomic)
    }
}
