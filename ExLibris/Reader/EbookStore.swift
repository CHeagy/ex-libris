import Foundation
import Observation

@MainActor
@Observable
final class EbookStore {
    static let shared = EbookStore()

    static let readableFormats: Set<String> = ["epub", "pdf"]

    struct Position: Codable {
        var location: String
        var progress: Double
        var updatedAt: Double
        var pending: Bool
        var base: String?
    }

    struct SavedEbook: Codable, Identifiable {
        let itemId: String
        var title: String
        var author: String?
        var format: String
        var fileName: String
        var bytes: Int64
        var savedAt: Date
        var hasAudio: Bool?
        var id: String { itemId }
    }

    private(set) var saved: [String: SavedEbook] = [:]
    private(set) var saving: Set<String> = []

    @ObservationIgnored private let directory: URL
    @ObservationIgnored private let manifestFile: URL
    @ObservationIgnored private let positionsFile: URL
    @ObservationIgnored private let locationsDirectory: URL
    @ObservationIgnored private var positions: [String: Position]
    @ObservationIgnored private var sendTask: Task<Void, Never>?
    @ObservationIgnored private var isFlushing = false

    private init() {
        let support = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
        directory = support.appendingPathComponent("Ebooks", isDirectory: true)
        manifestFile = support.appendingPathComponent("ebooks.json")
        positionsFile = support.appendingPathComponent("ebook-positions.json")
        locationsDirectory = FileManager.default.urls(for: .cachesDirectory, in: .userDomainMask)[0]
            .appendingPathComponent("epub-locations", isDirectory: true)
        for dir in [directory, locationsDirectory] {
            try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        }
        positions = (try? JSONDecoder().decode([String: Position].self, from: Data(contentsOf: positionsFile))) ?? [:]
        saved = (try? JSONDecoder().decode([String: SavedEbook].self, from: Data(contentsOf: manifestFile))) ?? [:]
        adoptUnlistedFiles()
    }

    // MARK: Files

    var savedList: [SavedEbook] { saved.values.sorted { $0.savedAt > $1.savedAt } }
    var totalBytes: Int64 { saved.values.reduce(0) { $0 + $1.bytes } }

    func isSaved(itemId: String) -> Bool { saved[itemId] != nil }

    func file(for item: LibraryItem) async throws -> URL {
        guard let format = item.media.ebookKind, Self.readableFormats.contains(format) else {
            throw EbookError.unsupported
        }
        let prefix = "\(item.id.safeFileName)-"
        let name = "\(prefix)\((item.media.ebookFile?.ino ?? "file").safeFileName).\(format)"
        let local = directory.appendingPathComponent(name)
        if FileManager.default.fileExists(atPath: local.path) {
            record(item, format: format, fileName: name)
            return local
        }

        let data = try await APIClient.shared.data("GET", "api/items/\(item.id)/ebook", timeout: 300)
        for old in (try? FileManager.default.contentsOfDirectory(atPath: directory.path)) ?? [] where old.hasPrefix(prefix) {
            try? FileManager.default.removeItem(at: directory.appendingPathComponent(old))
        }
        try data.write(to: local, options: .atomic)
        record(item, format: format, fileName: name)
        await saveCover(itemId: item.id)
        return local
    }

    func download(itemId: String) async throws {
        guard !saving.contains(itemId) else { return }
        saving.insert(itemId)
        defer { saving.remove(itemId) }
        let item = try await APIClient.shared.item(itemId)
        _ = try await file(for: item)
    }

    func savedFile(itemId: String) -> URL? {
        if let entry = saved[itemId] {
            let url = directory.appendingPathComponent(entry.fileName)
            if FileManager.default.fileExists(atPath: url.path) { return url }
        }
        let prefix = "\(itemId.safeFileName)-"
        let name = ((try? FileManager.default.contentsOfDirectory(atPath: directory.path)) ?? []).first { $0.hasPrefix(prefix) }
        return name.map { directory.appendingPathComponent($0) }
    }

    func remove(itemId: String) {
        if let url = savedFile(itemId: itemId) { try? FileManager.default.removeItem(at: url) }
        try? FileManager.default.removeItem(at: locationsDirectory.appendingPathComponent("\(itemId.safeFileName).json"))
        saved[itemId] = nil
        persistManifest()
        if !DownloadManager.shared.hasAnyDownload(itemId: itemId) {
            try? FileManager.default.removeItem(at: DownloadManager.coverURL(itemId: itemId))
        }
    }

    func removeAllBooks() {
        for itemId in Array(saved.keys) { remove(itemId: itemId) }
        try? FileManager.default.removeItem(at: directory)
        try? FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
    }

    func removeAll() {
        sendTask?.cancel()
        removeAllBooks()
        try? FileManager.default.removeItem(at: locationsDirectory)
        try? FileManager.default.removeItem(at: positionsFile)
        positions = [:]
        try? FileManager.default.createDirectory(at: locationsDirectory, withIntermediateDirectories: true)
    }

    private func record(_ item: LibraryItem, format: String, fileName: String) {
        let url = directory.appendingPathComponent(fileName)
        let bytes = ((try? FileManager.default.attributesOfItem(atPath: url.path))?[.size] as? NSNumber)?.int64Value ?? 0
        let existing = saved[item.id]
        let entry = SavedEbook(itemId: item.id, title: item.title, author: item.author, format: format,
                               fileName: fileName, bytes: bytes,
                               savedAt: existing.flatMap { $0.fileName == fileName ? $0.savedAt : nil } ?? Date(),
                               hasAudio: item.media.hasAudio)
        guard existing?.title != entry.title || existing?.author != entry.author || existing?.fileName != fileName
                || existing?.bytes != bytes || existing?.hasAudio != entry.hasAudio else { return }
        saved[item.id] = entry
        persistManifest()
    }

    private func adoptUnlistedFiles() {
        let listed = Set(saved.values.map(\.fileName))
        var found: [String] = []
        for name in (try? FileManager.default.contentsOfDirectory(atPath: directory.path)) ?? [] where !listed.contains(name) {
            let stem = (name as NSString).deletingPathExtension
            guard let dash = stem.lastIndex(of: "-") else { continue }
            let itemId = String(stem[..<dash])
            let url = directory.appendingPathComponent(name)
            let bytes = ((try? FileManager.default.attributesOfItem(atPath: url.path))?[.size] as? NSNumber)?.int64Value ?? 0
            let date = (try? FileManager.default.attributesOfItem(atPath: url.path))?[.modificationDate] as? Date ?? Date()
            saved[itemId] = SavedEbook(itemId: itemId, title: "", author: nil, format: (name as NSString).pathExtension.lowercased(),
                                       fileName: name, bytes: bytes, savedAt: date, hasAudio: nil)
            found.append(itemId)
        }
        guard !found.isEmpty else { return }
        persistManifest()
        Task {
            for itemId in found {
                guard let item = try? await APIClient.shared.item(itemId), let entry = saved[itemId] else { continue }
                record(item, format: entry.format, fileName: entry.fileName)
                await saveCover(itemId: itemId)
            }
        }
    }

    private func saveCover(itemId: String) async {
        let file = DownloadManager.coverURL(itemId: itemId)
        guard !FileManager.default.fileExists(atPath: file.path),
              let image = await ImageCache.shared.cover(itemId: itemId),
              let data = image.jpegData(compressionQuality: 0.85) else { return }
        try? FileManager.default.createDirectory(at: file.deletingLastPathComponent(), withIntermediateDirectories: true)
        try? data.write(to: file)
    }

    private func persistManifest() {
        guard let data = try? JSONEncoder().encode(saved) else { return }
        try? data.write(to: manifestFile, options: .atomic)
    }

    // MARK: EPUB locations

    func epubLocations(itemId: String) -> String? {
        try? String(contentsOf: locationsDirectory.appendingPathComponent("\(itemId.safeFileName).json"), encoding: .utf8)
    }

    func saveEpubLocations(_ json: String, itemId: String) {
        try? json.write(to: locationsDirectory.appendingPathComponent("\(itemId.safeFileName).json"), atomically: true, encoding: .utf8)
    }

    // MARK: Your place

    func startPosition(itemId: String) -> (location: String, progress: Double)? {
        let local = positions[itemId]
        let server = AppModel.shared.serverProgress(itemId: itemId)
        if let location = server?.ebookLocation, Self.serverMovedOn(server, since: local) {
            return (location, server?.ebookProgress ?? 0)
        }
        return local.map { ($0.location, $0.progress) }
    }

    private static func serverMovedOn(_ server: MediaProgress?, since local: Position?) -> Bool {
        guard let location = server?.ebookLocation, !location.isEmpty else { return false }
        guard let local else { return true }
        if location == local.location { return false }
        if let base = local.base, location == base { return false }
        return (server?.lastUpdate ?? 0) > local.updatedAt
    }

    func progress(itemId: String) -> Double? {
        startPosition(itemId: itemId)?.progress
    }

    func save(itemId: String, location: String, progress: Double) {
        let previous = positions[itemId]
        let base = previous?.pending == true ? previous?.base : AppModel.shared.serverProgress(itemId: itemId)?.ebookLocation
        positions[itemId] = Position(location: location, progress: progress,
                                     updatedAt: Date().timeIntervalSince1970 * 1000, pending: true, base: base)
        persist()
        sendTask?.cancel()
        sendTask = Task {
            try? await Task.sleep(for: .seconds(3))
            guard !Task.isCancelled else { return }
            await flushPending()
        }
    }

    func flushPending() async {
        guard !isFlushing, AppModel.shared.isSignedIn, positions.values.contains(where: \.pending) else { return }
        isFlushing = true
        defer { isFlushing = false }
        for (itemId, position) in positions where position.pending {
            if Self.serverMovedOn(AppModel.shared.serverProgress(itemId: itemId), since: position) {
                positions[itemId]?.pending = false
                continue
            }
            do {
                try await APIClient.shared.updateEbookProgress(itemId: itemId, location: position.location,
                                                               progress: position.progress)
                if positions[itemId]?.updatedAt == position.updatedAt { positions[itemId]?.pending = false }
            } catch {
                if NetworkMonitor.isConnectivityError(error) { break }
                if case APIError.unauthorized = error { break }
                positions[itemId]?.pending = false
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
