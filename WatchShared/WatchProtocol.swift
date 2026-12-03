import Foundation

// What the iPhone app and the Watch app say to each other over WatchConnectivity. Compiled into
// both. Everything travels as JSON in `Data`, so both ends share these types instead of
// agreeing on dictionary keys.
//
// - Phone → Watch: a `WatchContext` (the whole picture: signed in, what's playing, the choices
//   the player offers). Sent as the application context, so a Watch app that wasn't running gets
//   the latest when it opens, and as a live message while the Watch app is open.
// - Watch → Phone: a `WatchRequest`, answered with a `WatchReply` that carries the new context,
//   so the Watch shows the result of a button press without waiting for a separate update.

enum WatchLink {
    /// The application-context and complication-user-info key holding an encoded `WatchContext`.
    static let contextKey = "context"

    static func encode<T: Encodable>(_ value: T) -> Data? {
        try? JSONEncoder().encode(value)
    }

    static func decode<T: Decodable>(_ type: T.Type, from data: Data?) -> T? {
        guard let data else { return nil }
        return try? JSONDecoder().decode(type, from: data)
    }
}

/// Everything the Watch shows, as of when the phone sent it.
struct WatchContext: Codable, Equatable {
    /// When the phone made it. Messages can arrive out of order; the Watch keeps the newest.
    var sentAt: Date
    var isSignedIn: Bool
    /// What's loaded in the phone's player, or nil when nothing is.
    var player: WatchPlayerState?
    /// The phone's speed choices and sleep-timer lengths, so the Watch offers the same ones.
    var rates: [Double]
    var sleepMinutes: [Int]
    /// The phone's skip lengths, for the button icons (gobackward.15, goforward.30).
    var skipForward: Double
    var skipBackward: Double
}

struct WatchChapter: Codable, Equatable, Identifiable {
    var id: Int
    var title: String
    var start: Double
    var end: Double
}

/// The book or episode loaded in the phone's player, as of `updatedAt`.
struct WatchPlayerState: Codable, Equatable {
    var itemId: String
    var episodeId: String?
    var title: String
    var author: String
    /// Empty when the book has one chapter or none.
    var chapters: [WatchChapter]
    var isPlaying: Bool
    /// Seconds into the whole book or episode, and its length.
    var position: Double
    var duration: Double
    var rate: Double
    var updatedAt: Date
    /// When the sleep timer stops playback (for "end of chapter", the chapter's end at this speed).
    var sleepEnds: Date?
    var sleepAtChapterEnd: Bool
    /// Books can be bookmarked; podcast episodes can't (the server keys bookmarks by item).
    var canBookmark: Bool

    /// The position now, assuming it kept playing at the same speed since `updatedAt`.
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

    /// The span the Watch's progress bar covers: the current chapter, or the whole book.
    func span(at date: Date) -> (start: Double, end: Double) {
        if let c = chapter(at: date), c.end > c.start { return (c.start, c.end) }
        return (0, max(duration, 1))
    }

    func spanProgress(at date: Date) -> Double {
        let (start, end) = span(at: date)
        return min(1, max(0, (position(at: date) - start) / (end - start)))
    }

    /// Listening time left in the span, at the current speed.
    func spanRemaining(at date: Date) -> Double {
        max(0, span(at: date).end - position(at: date)) / max(rate, 0.1)
    }

    /// What the Watch's complications show, in the same form as the iPhone widgets.
    var snapshot: NowPlayingSnapshot {
        let now = Date()
        return NowPlayingSnapshot(itemId: itemId, episodeId: episodeId, title: title, author: author,
                                  chapter: chapter(at: now)?.title, isPlaying: isPlaying,
                                  position: position(at: now), duration: duration, rate: rate, updatedAt: now)
    }
}

/// A row in the Watch's Continue Listening list.
struct WatchShelfItem: Codable, Equatable, Identifiable {
    var itemId: String
    var episodeId: String?
    var title: String
    var subtitle: String?
    /// 0–1, or nil when not started.
    var progress: Double?
    var isDownloaded: Bool

    var id: String { "\(itemId)/\(episodeId ?? "")" }
}

/// What the Watch asks the phone to do.
enum WatchRequest: Codable, Equatable {
    /// Just send the latest context.
    case refresh
    /// Play or pause. With nothing loaded, resumes the most recent book.
    case togglePlay
    case skipForward
    case skipBackward
    case previousChapter
    case nextChapter
    /// Seconds into the whole book.
    case seek(to: Double)
    case setRate(Double)
    /// nil turns the timer off.
    case sleep(minutes: Int?)
    case sleepAtChapterEnd
    case addBookmark
    case play(itemId: String, episodeId: String?)
    case continueListening
    /// A JPEG of the item's cover, `side` pixels square.
    case cover(itemId: String, side: Int)
}

struct WatchReply: Codable {
    var context: WatchContext?
    var shelf: [WatchShelfItem]?
    var cover: Data?
    /// The name of the bookmark just added.
    var bookmarkTitle: String?
    /// Something went wrong on the phone (couldn't reach the server, say).
    var error: String?
}
