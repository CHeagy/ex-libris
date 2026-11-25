import Foundation
import Observation

extension Notification.Name {
    static let exLibrisBookmarksChanged = Notification.Name("exLibrisBookmarksChanged")
}

/// A saved moment in a book. Stored on the server with the user's account, so bookmarks made here
/// show up in the Audiobookshelf web player and other apps too. Podcast episodes can't have them:
/// the server keys bookmarks by item and time only.
struct Bookmark: Codable, Identifiable, Hashable {
    let libraryItemId: String
    var title: String
    /// Seconds from the start of the book.
    let time: Double
    /// Milliseconds since 1970.
    var createdAt: Double?

    var id: String { "\(libraryItemId)@\(time)" }

    init(libraryItemId: String, title: String, time: Double, createdAt: Double? = nil) {
        self.libraryItemId = libraryItemId
        self.title = title
        self.time = time
        self.createdAt = createdAt
    }

    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        libraryItemId = try c.decode(String.self, forKey: .libraryItemId)
        time = try c.decode(Double.self, forKey: .time)
        title = try c.decodeIfPresent(String.self, forKey: .title) ?? ""
        createdAt = try c.decodeIfPresent(Double.self, forKey: .createdAt)
    }

    /// The time as the server expects it in a URL: whole seconds without a trailing ".0".
    var timeParameter: String {
        time == time.rounded() ? String(Int(time)) : String(time)
    }
}

// MARK: - Endpoints

private struct BookmarkBody: Encodable {
    let time: Double
    let title: String
}

extension APIClient {
    func createBookmark(itemId: String, time: Double, title: String) async throws {
        try await send("POST", "api/me/item/\(itemId)/bookmark", body: BookmarkBody(time: time, title: title))
    }

    func renameBookmark(itemId: String, time: Double, title: String) async throws {
        try await send("PATCH", "api/me/item/\(itemId)/bookmark", body: BookmarkBody(time: time, title: title))
    }

    func deleteBookmark(itemId: String, timeParameter: String) async throws {
        try await send("DELETE", "api/me/item/\(itemId)/bookmark/\(timeParameter)")
    }
}

// MARK: - Store

/// All of the user's bookmarks. Changes show at once and are sent to the server in order;
/// made offline (in the car, say), they wait on the device until the server can be reached.
@MainActor
@Observable
final class BookmarkStore {
    static let shared = BookmarkStore()

    private enum Change: Codable {
        case create(Bookmark)
        case rename(Bookmark)
        case delete(itemId: String, timeParameter: String)
    }

    /// The server's bookmarks with changes not yet sent laid over them.
    private(set) var all: [Bookmark] = []
    /// The bookmark just added, for a brief confirmation. Cleared by whoever shows it.
    var justAdded: Bookmark?

    @ObservationIgnored private var server: [Bookmark] = []
    @ObservationIgnored private var queue: [Change] = []
    @ObservationIgnored private var isFlushing = false
    @ObservationIgnored private let fileURL: URL

    private struct Saved: Codable {
        var server: [Bookmark]
        var queue: [Change]
    }

    private init() {
        let dir = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
        try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        fileURL = dir.appendingPathComponent("bookmarks.json")
        if let saved = try? JSONDecoder().decode(Saved.self, from: Data(contentsOf: fileURL)) {
            server = saved.server
            queue = saved.queue
        }
        rebuild()
    }

    /// A book's bookmarks, in listening order.
    func bookmarks(itemId: String) -> [Bookmark] {
        all.filter { $0.libraryItemId == itemId }.sorted { $0.time < $1.time }
    }

    /// Whether the player can bookmark what's loaded: books only, not podcast episodes.
    static var canBookmarkCurrent: Bool {
        guard let current = PlayerManager.shared.current else { return false }
        return current.episodeId == nil
    }

    // MARK: Changes

    /// Bookmarks the player's position, named after the chapter.
    @discardableResult
    func addAtCurrentPosition() -> Bookmark? {
        let player = PlayerManager.shared
        guard Self.canBookmarkCurrent, let current = player.current else { return nil }
        let bookmark = add(itemId: current.itemId, time: player.currentTime, title: player.currentChapter?.title ?? "Bookmark")
        justAdded = bookmark
        Task {
            try? await Task.sleep(for: .seconds(4))
            if justAdded?.id == bookmark.id { justAdded = nil }
        }
        return bookmark
    }

    /// Adds a bookmark at a whole second. Returns the existing one if there's already a bookmark there.
    @discardableResult
    func add(itemId: String, time: Double, title: String) -> Bookmark {
        let time = max(0, time.rounded(.down))
        if let existing = all.first(where: { $0.libraryItemId == itemId && $0.time == time }) { return existing }
        let bookmark = Bookmark(libraryItemId: itemId, title: title, time: time, createdAt: Date().timeIntervalSince1970 * 1000)
        enqueue(.create(bookmark))
        return bookmark
    }

    func rename(_ bookmark: Bookmark, to title: String) {
        let title = title.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !title.isEmpty, title != bookmark.title else { return }
        var renamed = bookmark
        renamed.title = title
        enqueue(.rename(renamed))
    }

    func delete(_ bookmark: Bookmark) {
        if justAdded?.id == bookmark.id { justAdded = nil }
        enqueue(.delete(itemId: bookmark.libraryItemId, timeParameter: bookmark.timeParameter))
    }

    private func enqueue(_ change: Change) {
        queue.append(change)
        rebuild()
        save()
        Task { await flush() }
    }

    // MARK: Server

    /// Takes the bookmarks from the server's copy of the account (`/api/me`).
    func applyServer(_ bookmarks: [Bookmark]) {
        server = bookmarks
        rebuild()
        save()
    }

    /// Sends waiting changes to the server, oldest first. Stops at the first one that fails
    /// to reach it, and drops any the server refuses (a bookmark deleted elsewhere, say).
    func flush() async {
        guard !isFlushing, !queue.isEmpty, AppModel.shared.isSignedIn else { return }
        isFlushing = true
        defer { isFlushing = false }
        let api = APIClient.shared
        while let change = queue.first {
            do {
                switch change {
                case .create(let b): try await api.createBookmark(itemId: b.libraryItemId, time: b.time, title: b.title)
                case .rename(let b): try await api.renameBookmark(itemId: b.libraryItemId, time: b.time, title: b.title)
                case .delete(let itemId, let time): try await api.deleteBookmark(itemId: itemId, timeParameter: time)
                }
            } catch APIError.http(let status, _) where (400..<500).contains(status) && status != 401 {
                // Refused: skip it rather than retrying forever.
            } catch {
                break // offline or the server is down; try again later
            }
            // Signing out while the request was in flight clears the queue.
            guard !queue.isEmpty else { return }
            queue.removeFirst()
            server = Self.applying([change], to: server)
            save()
        }
    }

    func reset() {
        server = []
        queue = []
        justAdded = nil
        rebuild()
        save()
    }

    // MARK: Private

    private func rebuild() {
        all = Self.applying(queue, to: server)
        NotificationCenter.default.post(name: .exLibrisBookmarksChanged, object: nil)
    }

    private static func applying(_ changes: [Change], to list: [Bookmark]) -> [Bookmark] {
        var list = list
        for change in changes {
            switch change {
            case .create(let b):
                if let i = list.firstIndex(where: { $0.id == b.id }) { list[i].title = b.title } else { list.append(b) }
            case .rename(let b):
                if let i = list.firstIndex(where: { $0.id == b.id }) { list[i].title = b.title }
            case .delete(let itemId, let time):
                list.removeAll { $0.libraryItemId == itemId && $0.timeParameter == time }
            }
        }
        return list
    }

    private func save() {
        guard let data = try? JSONEncoder().encode(Saved(server: server, queue: queue)) else { return }
        try? data.write(to: fileURL, options: .atomic)
    }
}
