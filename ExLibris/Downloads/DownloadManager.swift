import Foundation
import Observation

extension Notification.Name {
    static let exLibrisDownloadsChanged = Notification.Name("exLibrisDownloadsChanged")
}

/// A book or podcast episode saved on the phone for offline listening.
struct DownloadRecord: Codable, Identifiable {
    enum State: String, Codable { case downloading, completed, failed }

    struct Track: Codable {
        let index: Int
        let startOffset: Double
        let duration: Double
        let fileName: String
        let remotePath: String
        var done: Bool
    }

    var id: String { key }
    let key: String
    let itemId: String
    let episodeId: String?
    let title: String
    let author: String?
    /// For episodes: the show's name.
    let podcastTitle: String?
    let duration: Double
    let chapters: [Chapter]
    /// Optional so manifests saved by earlier versions still load.
    var series: [SeriesRef]?
    var tracks: [Track]
    var state: State
    var bytes: Int64
    let addedAt: Date
    var errorMessage: String?

    var isComplete: Bool { state == .completed }
}

/// Downloads audio with a background URLSession, so transfers keep going when the app is closed.
@MainActor
@Observable
final class DownloadManager {
    static let shared = DownloadManager()

    private(set) var records: [String: DownloadRecord] = [:]
    /// 0...1 for items that are downloading.
    private(set) var progress: [String: Double] = [:]

    var allowCellular: Bool {
        get { access(keyPath: \.allowCellular); return UserDefaults.standard.bool(forKey: "allowCellularDownloads") }
        set { withMutation(keyPath: \.allowCellular) { UserDefaults.standard.set(newValue, forKey: "allowCellularDownloads") } }
    }

    /// Set by the app delegate when iOS wakes the app to finish background transfers.
    @ObservationIgnored var backgroundCompletionHandler: (() -> Void)?

    @ObservationIgnored private let api = APIClient.shared
    @ObservationIgnored private var trackFractions: [String: [Int: Double]] = [:]
    @ObservationIgnored private var retries: [String: Int] = [:]
    @ObservationIgnored private let sessionDelegate = DownloadSessionDelegate()
    @ObservationIgnored private lazy var session: URLSession = {
        let config = URLSessionConfiguration.background(withIdentifier: "in.lyfa.exlibris.downloads")
        config.isDiscretionary = false
        config.sessionSendsLaunchEvents = true
        config.httpMaximumConnectionsPerHost = 3
        return URLSession(configuration: config, delegate: sessionDelegate, delegateQueue: nil)
    }()

    nonisolated static let baseURL: URL = {
        var url = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
            .appendingPathComponent("Downloads", isDirectory: true)
        try? FileManager.default.createDirectory(at: url, withIntermediateDirectories: true)
        var values = URLResourceValues()
        values.isExcludedFromBackup = true // big, and can be downloaded again
        try? url.setResourceValues(values)
        return url
    }()

    nonisolated static func folderURL(for key: String) -> URL {
        baseURL.appendingPathComponent(key.safeFileName, isDirectory: true)
    }

    nonisolated static func coverURL(itemId: String) -> URL {
        baseURL.appendingPathComponent("covers", isDirectory: true).appendingPathComponent("\(itemId.safeFileName).jpg")
    }

    private var manifestURL: URL { Self.baseURL.appendingPathComponent("downloads.json") }

    private init() {
        if let data = try? Data(contentsOf: manifestURL),
           let saved = try? JSONDecoder().decode([String: DownloadRecord].self, from: data) {
            records = saved
        }
        _ = session // reconnect to transfers that ran while the app was closed
        Task { await resumeIncomplete() }
    }

    // MARK: Queries

    var completed: [DownloadRecord] {
        records.values.filter(\.isComplete).sorted { $0.addedAt > $1.addedAt }
    }

    var active: [DownloadRecord] {
        records.values.filter { !$0.isComplete }.sorted { $0.addedAt > $1.addedAt }
    }

    var totalBytes: Int64 { records.values.reduce(0) { $0 + $1.bytes } }

    func record(itemId: String, episodeId: String? = nil) -> DownloadRecord? {
        records[MediaProgress.key(itemId, episodeId)]
    }

    func isDownloaded(itemId: String, episodeId: String? = nil) -> Bool {
        record(itemId: itemId, episodeId: episodeId)?.isComplete == true
    }

    /// True when any download of this item (the book, or any episode of the show) is on the phone.
    func hasAnyDownload(itemId: String) -> Bool {
        records.values.contains { $0.itemId == itemId && $0.isComplete }
    }

    func localFileURL(_ record: DownloadRecord, track: DownloadRecord.Track) -> URL {
        Self.folderURL(for: record.key).appendingPathComponent(track.fileName)
    }

    // MARK: Starting & removing

    func download(itemId: String, episodeId: String? = nil) async throws {
        let key = MediaProgress.key(itemId, episodeId)
        if let existing = records[key], existing.state != .failed { return }

        let item = try await api.item(itemId)
        let audioTracks: [AudioTrack]
        let title: String
        let duration: Double
        let chapters: [Chapter]
        var podcastTitle: String?

        if let episodeId {
            guard let episode = item.media.episodes?.elements.first(where: { $0.id == episodeId }),
                  let track = episode.audioTrack else { throw DownloadError.noAudio }
            audioTracks = [track]
            title = episode.displayTitle
            duration = episode.totalDuration ?? track.duration
            chapters = []
            podcastTitle = item.title
        } else {
            guard let tracks = item.media.tracks, !tracks.isEmpty else { throw DownloadError.noAudio }
            audioTracks = tracks
            title = item.title
            duration = item.media.duration ?? tracks.reduce(0) { $0 + $1.duration }
            chapters = item.media.chapters ?? []
        }

        let tracks = audioTracks.enumerated().map { offset, t in
            DownloadRecord.Track(index: offset, startOffset: t.startOffset, duration: t.duration,
                                 fileName: "track-\(offset + 1).\(t.fileExtension.safeFileName)", remotePath: t.contentUrl, done: false)
        }
        let record = DownloadRecord(key: key, itemId: itemId, episodeId: episodeId, title: title, author: item.author,
                                    podcastTitle: podcastTitle, duration: duration, chapters: chapters,
                                    series: episodeId == nil ? item.media.metadata.series?.items : nil, tracks: tracks,
                                    state: .downloading, bytes: 0, addedAt: Date(), errorMessage: nil)
        records[key] = record
        progress[key] = 0
        trackFractions[key] = [:]
        save()
        try? FileManager.default.createDirectory(at: Self.folderURL(for: key), withIntermediateDirectories: true)

        for track in tracks { enqueue(record, track) }
        await saveCover(itemId: itemId)
    }

    func cancelOrRemove(itemId: String, episodeId: String? = nil) async {
        let key = MediaProgress.key(itemId, episodeId)
        guard let record = records[key] else { return }
        let player = PlayerManager.shared
        if player.isPlayingLocalFile, player.isCurrent(itemId: itemId, episodeId: episodeId) {
            // Keep listening by streaming; stop only if that's not possible (offline).
            if !(await player.switchToStreaming()) { await player.stop() }
        }
        for task in await session.allTasks where task.taskDescription?.hasPrefix(key + "|") == true {
            task.cancel()
        }
        try? FileManager.default.removeItem(at: Self.folderURL(for: key))
        records[key] = nil
        progress[key] = nil
        trackFractions[key] = nil
        if !records.values.contains(where: { $0.itemId == record.itemId }),
           !EbookStore.shared.isSaved(itemId: record.itemId) { // a saved ebook shares the cover
            try? FileManager.default.removeItem(at: Self.coverURL(itemId: record.itemId))
        }
        save()
    }

    func removeAll() async {
        for record in Array(records.values) {
            await cancelOrRemove(itemId: record.itemId, episodeId: record.episodeId)
        }
    }

    /// Re-starts any track that isn't on the phone and isn't transferring (after a relaunch or a failure).
    func resumeIncomplete() async {
        let running = Set(await session.allTasks.compactMap(\.taskDescription))
        for record in records.values where record.state == .downloading {
            for track in record.tracks where !track.done {
                if !running.contains(taskDescription(record, track)) { enqueue(record, track) }
            }
            checkComplete(record.key)
        }
    }

    func retry(itemId: String, episodeId: String? = nil) {
        let key = MediaProgress.key(itemId, episodeId)
        guard var record = records[key] else { return }
        record.state = .downloading
        record.errorMessage = nil
        records[key] = record
        retries = retries.filter { !$0.key.hasPrefix(key + "|") }
        save()
        Task { await resumeIncomplete() }
    }

    // MARK: Transfers

    private func taskDescription(_ record: DownloadRecord, _ track: DownloadRecord.Track) -> String {
        "\(record.key)|\(track.index)|\(track.fileName)"
    }

    private func enqueue(_ record: DownloadRecord, _ track: DownloadRecord.Track) {
        guard let url = try? api.url(track.remotePath) else { return }
        var request = URLRequest(url: url)
        if let token = api.currentAccessToken { request.setValue("Bearer \(token)", forHTTPHeaderField: "Authorization") }
        request.allowsCellularAccess = allowCellular
        request.allowsExpensiveNetworkAccess = allowCellular
        let task = session.downloadTask(with: request)
        task.taskDescription = taskDescription(record, track)
        task.resume()
    }

    fileprivate func didWrite(_ info: DownloadTaskInfo, fraction: Double) {
        guard let record = records[info.key] else { return }
        trackFractions[info.key, default: [:]][info.index] = fraction
        let total = max(record.duration, 1)
        let done = record.tracks.reduce(0.0) { sum, t in
            sum + t.duration * (t.done ? 1 : (trackFractions[info.key]?[t.index] ?? 0))
        }
        progress[info.key] = min(1, done / total)
    }

    fileprivate func didFinishTrack(_ info: DownloadTaskInfo) {
        guard var record = records[info.key], let i = record.tracks.firstIndex(where: { $0.index == info.index }) else { return }
        record.tracks[i].done = true
        records[info.key] = record
        save()
        checkComplete(info.key)
    }

    fileprivate func didFail(_ info: DownloadTaskInfo, status: Int?, error: Error?) {
        guard records[info.key] != nil else { return }
        let retryKey = "\(info.key)|\(info.index)"
        let attempts = retries[retryKey, default: 0]
        if attempts < 3 {
            retries[retryKey] = attempts + 1
            Task {
                if status == 401 { try? await api.refresh() } // access tokens only last an hour
                guard let record = records[info.key], let track = record.tracks.first(where: { $0.index == info.index }) else { return }
                enqueue(record, track)
            }
            return
        }
        records[info.key]?.state = .failed
        records[info.key]?.errorMessage = error?.localizedDescription ?? status.map { "Server error (\($0))" } ?? "Download failed"
        progress[info.key] = nil
        save()
    }

    private func checkComplete(_ key: String) {
        guard var record = records[key], record.state == .downloading, record.tracks.allSatisfy(\.done) else { return }
        record.state = .completed
        record.bytes = Self.folderSize(Self.folderURL(for: key))
        records[key] = record
        progress[key] = nil
        trackFractions[key] = nil
        save()
    }

    fileprivate func finishBackgroundEvents() {
        backgroundCompletionHandler?()
        backgroundCompletionHandler = nil
    }

    private func saveCover(itemId: String) async {
        let file = Self.coverURL(itemId: itemId)
        guard !FileManager.default.fileExists(atPath: file.path),
              let image = await ImageCache.shared.cover(itemId: itemId),
              let data = image.jpegData(compressionQuality: 0.85) else { return }
        try? FileManager.default.createDirectory(at: file.deletingLastPathComponent(), withIntermediateDirectories: true)
        try? data.write(to: file)
    }

    private func save() {
        if let data = try? JSONEncoder().encode(records) { try? data.write(to: manifestURL, options: .atomic) }
        NotificationCenter.default.post(name: .exLibrisDownloadsChanged, object: nil)
    }

    private static func folderSize(_ url: URL) -> Int64 {
        let files = FileManager.default.enumerator(at: url, includingPropertiesForKeys: [.fileSizeKey])
        var total: Int64 = 0
        while let file = files?.nextObject() as? URL {
            total += Int64((try? file.resourceValues(forKeys: [.fileSizeKey]).fileSize) ?? 0)
        }
        return total
    }
}

extension String {
    /// The string as a single, harmless file or folder name. IDs and file extensions come from the
    /// server, so a "/" or ".." in one must not reach outside the app's own folders.
    /// Audiobookshelf's IDs and the usual extensions pass through unchanged.
    var safeFileName: String {
        let allowed = CharacterSet.alphanumerics.union(CharacterSet(charactersIn: "-_"))
        let cleaned = String(unicodeScalars.map { allowed.contains($0) ? Character($0) : "_" })
        return cleaned.isEmpty ? "_" : cleaned
    }
}

enum DownloadError: LocalizedError {
    case noAudio
    var errorDescription: String? { "The server didn't list any audio files for this item." }
}

/// Parsed from a task's description: "key|trackIndex|fileName".
fileprivate struct DownloadTaskInfo {
    let key: String
    let index: Int
    let fileName: String

    init?(_ description: String?) {
        let parts = description?.split(separator: "|", maxSplits: 2).map(String.init) ?? []
        guard parts.count == 3, let index = Int(parts[1]) else { return nil }
        key = parts[0]; self.index = index; fileName = parts[2]
    }
}

/// URLSession calls this on a background queue. Files must be moved before the callback returns.
private final class DownloadSessionDelegate: NSObject, URLSessionDownloadDelegate {
    private let lock = NSLock()
    private var handled = Set<Int>()

    func urlSession(_ session: URLSession, downloadTask: URLSessionDownloadTask, didWriteData bytesWritten: Int64,
                    totalBytesWritten: Int64, totalBytesExpectedToWrite: Int64) {
        guard let info = DownloadTaskInfo(downloadTask.taskDescription), totalBytesExpectedToWrite > 0 else { return }
        let fraction = Double(totalBytesWritten) / Double(totalBytesExpectedToWrite)
        Task { @MainActor in DownloadManager.shared.didWrite(info, fraction: fraction) }
    }

    func urlSession(_ session: URLSession, downloadTask: URLSessionDownloadTask, didFinishDownloadingTo location: URL) {
        guard let info = DownloadTaskInfo(downloadTask.taskDescription) else { return }
        markHandled(downloadTask)
        let status = (downloadTask.response as? HTTPURLResponse)?.statusCode ?? 0
        guard (200..<300).contains(status) else {
            Task { @MainActor in DownloadManager.shared.didFail(info, status: status, error: nil) }
            return
        }
        let folder = DownloadManager.folderURL(for: info.key)
        let destination = folder.appendingPathComponent(info.fileName)
        do {
            try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
            try? FileManager.default.removeItem(at: destination)
            try FileManager.default.moveItem(at: location, to: destination)
            Task { @MainActor in DownloadManager.shared.didFinishTrack(info) }
        } catch {
            Task { @MainActor in DownloadManager.shared.didFail(info, status: nil, error: error) }
        }
    }

    func urlSession(_ session: URLSession, task: URLSessionTask, didCompleteWithError error: Error?) {
        guard let error, !wasHandled(task), let info = DownloadTaskInfo(task.taskDescription) else { return }
        if (error as NSError).code == NSURLErrorCancelled { return }
        Task { @MainActor in DownloadManager.shared.didFail(info, status: nil, error: error) }
    }

    func urlSessionDidFinishEvents(forBackgroundURLSession session: URLSession) {
        Task { @MainActor in DownloadManager.shared.finishBackgroundEvents() }
    }

    private func markHandled(_ task: URLSessionTask) {
        lock.lock(); handled.insert(task.taskIdentifier); lock.unlock()
    }

    private func wasHandled(_ task: URLSessionTask) -> Bool {
        lock.lock(); defer { lock.unlock() }
        return handled.contains(task.taskIdentifier)
    }
}
