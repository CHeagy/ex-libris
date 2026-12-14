#if os(iOS)
import ActivityKit
#endif
import Foundation

enum WidgetKinds {
    static let nowPlaying = "NowPlaying"
}

enum SharedStore {
    static let groupId = "group.in.lyfa.exlibris"

    static var defaults: UserDefaults? { UserDefaults(suiteName: groupId) }

    static var container: URL? {
        FileManager.default.containerURL(forSecurityApplicationGroupIdentifier: groupId)
    }

    static var coverURL: URL? { container?.appendingPathComponent("now-playing-cover.jpg") }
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

struct NowPlayingSnapshot: Codable, Equatable {
    var itemId: String
    var episodeId: String?
    var title: String
    var author: String
    var chapter: String?
    var isPlaying: Bool
    var position: Double
    var duration: Double
    var rate: Double
    var updatedAt: Date

    func position(at date: Date) -> Double {
        guard isPlaying else { return position }
        return min(duration, position + max(0, date.timeIntervalSince(updatedAt)) * rate)
    }

    func progress(at date: Date) -> Double {
        duration > 0 ? min(1, position(at: date) / duration) : 0
    }

    func timeLeft(at date: Date) -> Double {
        max(0, duration - position(at: date)) / max(rate, 0.1)
    }
}

#if os(iOS)
struct ListeningActivityAttributes: ActivityAttributes {
    struct ContentState: Codable, Hashable {
        var chapter: String?
        var isPlaying: Bool
        var chapterStart: Date
        var chapterEnd: Date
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
    var widgetDuration: String {
        guard isFinite, self > 0 else { return "0m" }
        let total = Int(self)
        let h = total / 3600, m = (total % 3600) / 60
        if h > 0 { return m > 0 ? "\(h)h \(m)m" : "\(h)h" }
        return m > 0 ? "\(m)m" : "<1m"
    }
}
