import Foundation

/// Books' EPUB and PDF files, kept on the device once opened so they read offline, and your place in
/// each. Your place is saved on the device at once and sent to the server shortly after (or once
/// you're back online), in the same form as the Audiobookshelf web reader, so either can pick up
/// where the other left off.
@MainActor
final class EbookStore {
    static let shared = EbookStore()

    /// The formats the reader opens.
    static let readableFormats: Set<String> = ["epub", "pdf"]

    struct Position: Codable {
        var location: String
        var progress: Double
        /// Milliseconds since 1970, like the server's `lastUpdate`.
        var updatedAt: Double
        var pending: Bool
    }

    private let directory: URL
    private let positionsFile: URL
    private let locationsDirectory: URL
    private var positions: [String: Position]
    private var sendTask: Task<Void, Never>?
    private var isFlushing = false

    private init() {
        let support = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
        directory = support.appendingPathComponent("Ebooks", isDirectory: true)
        positionsFile = support.appendingPathComponent("ebook-positions.json")
        locationsDirectory = FileManager.default.urls(for: .cachesDirectory, in: .userDomainMask)[0]
            .appendingPathComponent("epub-locations", isDirectory: true)
        for dir in [directory, locationsDirectory] {
            try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        }
        positions = (try? JSONDecoder().decode([String: Position].self, from: Data(contentsOf: positionsFile))) ?? [:]
    }

    // MARK: Files

    /// The book's ebook on the device, fetching it first if it isn't there yet. A new file on the
    /// server (its ID changes) replaces the old copy.
    func file(for item: LibraryItem) async throws -> URL {
        guard let format = item.media.ebookKind, Self.readableFormats.contains(format) else {
            throw EbookError.unsupported
        }
        let prefix = "\(item.id.safeFileName)-"
        let local = directory.appendingPathComponent("\(prefix)\((item.media.ebookFile?.ino ?? "file").safeFileName).\(format)")
        if FileManager.default.fileExists(atPath: local.path) { return local }

        let data = try await APIClient.shared.data("GET", "api/items/\(item.id)/ebook", timeout: 300)
        for old in (try? FileManager.default.contentsOfDirectory(atPath: directory.path)) ?? [] where old.hasPrefix(prefix) {
            try? FileManager.default.removeItem(at: directory.appendingPathComponent(old))
        }
        try data.write(to: local, options: .atomic)
        return local
    }

    /// A copy already on the device, for reading offline.
    func savedFile(for item: LibraryItem) -> URL? {
        let prefix = "\(item.id.safeFileName)-"
        let name = ((try? FileManager.default.contentsOfDirectory(atPath: directory.path)) ?? []).first { $0.hasPrefix(prefix) }
        return name.map { directory.appendingPathComponent($0) }
    }

    /// Signing out: books and positions belong to the account.
    func removeAll() {
        sendTask?.cancel()
        try? FileManager.default.removeItem(at: directory)
        try? FileManager.default.removeItem(at: locationsDirectory)
        try? FileManager.default.removeItem(at: positionsFile)
        positions = [:]
        for dir in [directory, locationsDirectory] {
            try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        }
    }

    // MARK: EPUB locations

    /// epub.js's page map for a book, which takes a while to work out, saved from the last time.
    func epubLocations(itemId: String) -> String? {
        try? String(contentsOf: locationsDirectory.appendingPathComponent("\(itemId.safeFileName).json"), encoding: .utf8)
    }

    func saveEpubLocations(_ json: String, itemId: String) {
        try? json.write(to: locationsDirectory.appendingPathComponent("\(itemId.safeFileName).json"), atomically: true, encoding: .utf8)
    }

    // MARK: Your place

    /// Where to open the book: the newer of the server's position and this device's.
    func startPosition(itemId: String) -> (location: String, progress: Double)? {
        let local = positions[itemId]
        let server = AppModel.shared.serverProgress(itemId: itemId)
        if let location = server?.ebookLocation, !location.isEmpty,
           (server?.lastUpdate ?? 0) > (local?.updatedAt ?? 0) {
            return (location, server?.ebookProgress ?? 0)
        }
        return local.map { ($0.location, $0.progress) }
    }

    /// How far through the book you are, as last known on this device or the server.
    func progress(itemId: String) -> Double? {
        startPosition(itemId: itemId)?.progress
    }

    /// Saves your place on the device, and on the server once you've stopped turning pages for a moment.
    func save(itemId: String, location: String, progress: Double) {
        positions[itemId] = Position(location: location, progress: progress,
                                     updatedAt: Date().timeIntervalSince1970 * 1000, pending: true)
        persist()
        sendTask?.cancel()
        sendTask = Task {
            try? await Task.sleep(for: .seconds(3))
            guard !Task.isCancelled else { return }
            await flushPending()
        }
    }

    /// Sends positions saved while offline (or not sent yet), unless the server has a newer one.
    func flushPending() async {
        guard !isFlushing, AppModel.shared.isSignedIn, positions.values.contains(where: \.pending) else { return }
        isFlushing = true
        defer { isFlushing = false }
        for (itemId, position) in positions where position.pending {
            if let server = AppModel.shared.serverProgress(itemId: itemId),
               (server.lastUpdate ?? 0) > position.updatedAt, server.ebookLocation != nil {
                positions[itemId]?.pending = false // read further on another device since
                continue
            }
            do {
                try await APIClient.shared.updateEbookProgress(itemId: itemId, location: position.location,
                                                               progress: position.progress)
                // Only clear it if no newer page turn arrived while this was sending.
                if positions[itemId]?.updatedAt == position.updatedAt { positions[itemId]?.pending = false }
            } catch {
                break // offline; try again later
            }
        }
        persist()
    }

    private func persist() {
        guard let data = try? JSONEncoder().encode(positions) else { return }
        try? data.write(to: positionsFile, options: .atomic)
    }
}

enum EbookError: LocalizedError {
    case unsupported
    var errorDescription: String? { "Ex Libris can read EPUB and PDF ebooks only." }
}
