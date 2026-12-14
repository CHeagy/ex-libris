import Foundation

enum WatchLink {
    static let contextKey = "context"

    static func encode<T: Encodable>(_ value: T) -> Data? {
        try? JSONEncoder().encode(value)
    }

    static func decode<T: Decodable>(_ type: T.Type, from data: Data?) -> T? {
        guard let data else { return nil }
        return try? JSONDecoder().decode(type, from: data)
    }
}

struct WatchContext: Codable, Equatable {
    var sentAt: Date
    var isSignedIn: Bool
    var player: WatchPlayerState?
    var rates: [Double]
    var sleepMinutes: [Int]
    var skipForward: Double
    var skipBackward: Double
}

struct WatchChapter: Codable, Equatable, Identifiable {
    var id: Int
    var title: String
    var start: Double
    var end: Double
}

struct WatchPlayerState: Codable, Equatable {
    var itemId: String
    var episodeId: String?
    var title: String
    var author: String
    var chapters: [WatchChapter]
    var isPlaying: Bool
    var position: Double
    var duration: Double
    var rate: Double
    var updatedAt: Date
    var sleepEnds: Date?
    var sleepAtChapterEnd: Bool
    var canBookmark: Bool

    func position(at date: Date) -> Double {
        guard isPlaying else { return position }
        return min(duration, position + max(0, date.timeIntervalSince(updatedAt)) * rate)
    }

    func chapterIndex(at date: Date) -> Int? {
        let t = position(at: date)
        return chapters.lastIndex { $0.start <= t + 0.5 }
    }

    func chapter(at date: Date) -> WatchChapter? {
        chapterIndex(at: date).map { chapters[$0] }
    }

    func span(at date: Date) -> (start: Double, end: Double) {
        if let c = chapter(at: date), c.end > c.start { return (c.start, c.end) }
        return (0, max(duration, 1))
    }

    func spanProgress(at date: Date) -> Double {
        let (start, end) = span(at: date)
        return min(1, max(0, (position(at: date) - start) / (end - start)))
    }

    func spanRemaining(at date: Date) -> Double {
        max(0, span(at: date).end - position(at: date)) / max(rate, 0.1)
    }

    var snapshot: NowPlayingSnapshot {
        let now = Date()
        return NowPlayingSnapshot(itemId: itemId, episodeId: episodeId, title: title, author: author,
                                  chapter: chapter(at: now)?.title, isPlaying: isPlaying,
                                  position: position(at: now), duration: duration, rate: rate, updatedAt: now)
    }
}

struct WatchShelfItem: Codable, Equatable, Identifiable {
    var itemId: String
    var episodeId: String?
    var title: String
    var subtitle: String?
    var progress: Double?
    var isDownloaded: Bool

    var id: String { "\(itemId)/\(episodeId ?? "")" }
}

enum WatchRequest: Codable, Equatable {
    case refresh
    case togglePlay
    case skipForward
    case skipBackward
    case previousChapter
    case nextChapter
    case seek(to: Double)
    case setRate(Double)
    case sleep(minutes: Int?)
    case sleepAtChapterEnd
    case addBookmark
    case play(itemId: String, episodeId: String?)
    case continueListening
    case cover(itemId: String, side: Int)
}

struct WatchReply: Codable {
    var context: WatchContext?
    var shelf: [WatchShelfItem]?
    var cover: Data?
    var bookmarkTitle: String?
    var error: String?
}
