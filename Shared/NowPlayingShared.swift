#if os(iOS)
import ActivityKit
#endif
import Foundation

// Shared by the iPhone app and its widget extension (ExLibrisWidgets): what's playing, written by
// the app into the App Group so the Home Screen widget, the Lock Screen widget and the Live
// Activity can show it. The Watch app and its complications use it the same way, with the
// Watch's own App Group container (filled from what the phone sends over WatchConnectivity).

enum WidgetKinds {
    static let nowPlaying = "NowPlaying"
}

enum SharedStore {
    static let groupId = "group.in.lyfa.exlibris"

    static var defaults: UserDefaults? { UserDefaults(suiteName: groupId) }

    static var container: URL? {
        FileManager.default.containerURL(forSecurityApplicationGroupIdentifier: groupId)
    }

    /// The cover of what's playing, about 300 points square, for widgets.
    static var coverURL: URL? { container?.appendingPathComponent("now-playing-cover.jpg") }
    /// A small copy for the Live Activity, which only allows small images.
    static var smallCoverURL: URL? { container?.appendingPathComponent("now-playing-cover-small.jpg") }

    private static let snapshotKey = "nowPlaying"

    static func load() -> NowPlayingSnapshot? {
        guard let data = defaults?.data(forKey: snapshotKey) else { return nil }
        return try? JSONDecoder().decode(NowPlayingSnapshot.self, from: data)
    }

    static func save(_ snapshot: NowPlayingSnapshot?) {
        if let snapshot, let data = try? JSONEncoder().encode(snapshot) {
            defaults?.set(data, forKey: snapshotKey)
        } else {
            defaults?.removeObject(forKey: snapshotKey)
        }
    }
}

/// The book or episode loaded in the player, as of `updatedAt`.
struct NowPlayingSnapshot: Codable, Equatable {
    var itemId: String
    var episodeId: String?
    var title: String
    var author: String
    var chapter: String?
    var isPlaying: Bool
    /// Seconds into the whole book or episode, and its length.
    var position: Double
    var duration: Double
    var rate: Double
    var updatedAt: Date

    /// The position now, assuming it kept playing at the same speed since `updatedAt`.
    func position(at date: Date) -> Double {
        guard isPlaying else { return position }
        return min(duration, position + max(0, date.timeIntervalSince(updatedAt)) * rate)
    }

    func progress(at date: Date) -> Double {
        duration > 0 ? min(1, position(at: date) / duration) : 0
    }

    /// Listening time left at the current speed.
    func timeLeft(at date: Date) -> Double {
        max(0, duration - position(at: date)) / max(rate, 0.1)
    }
}

#if os(iOS)
/// The Live Activity on the Lock Screen and in the Dynamic Island while a book plays.
struct ListeningActivityAttributes: ActivityAttributes {
    struct ContentState: Codable, Hashable {
        var chapter: String?
        var isPlaying: Bool
        /// Wall-clock span of the current chapter (or the whole book) at the playback speed. While
        /// playing, the progress bar and countdown run from these without further updates.
        var chapterStart: Date
        var chapterEnd: Date
        /// For the paused state, which shows fixed values.
        var pausedProgress: Double
        var pausedRemaining: Double
        var sleepEnds: Date?
    }

    var itemId: String
    var title: String
    var author: String
}
#endif

extension Double {
    /// "3h 12m", "12m", "<1m".
    var widgetDuration: String {
        guard isFinite, self > 0 else { return "0m" }
        let total = Int(self)
        let h = total / 3600, m = (total % 3600) / 60
        if h > 0 { return m > 0 ? "\(h)h \(m)m" : "\(h)h" }
        return m > 0 ? "\(m)m" : "<1m"
    }
}
