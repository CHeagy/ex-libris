#if os(iOS)
import ActivityKit
import UIKit
import WidgetKit

/// Keeps the widgets and the Live Activity in step with the player. The player calls `update`
/// whenever its Now Playing info changes (play, pause, seek, chapter, speed, sleep timer).
@MainActor
final class WidgetBridge {
    static let shared = WidgetBridge()

    private var lastSnapshot: NowPlayingSnapshot?
    private var lastReload = Date.distantPast
    private var coverItemId: String?
    private var activity: Activity<ListeningActivityAttributes>?
    private var lastState: ListeningActivityAttributes.ContentState?

    /// How long a paused Live Activity stays before it's closed (next time the app is opened).
    private let pausedActivityLifetime: TimeInterval = 30 * 60
    private var pausedSince: Date?

    /// At launch nothing is playing: mark the saved snapshot paused and close Live Activities
    /// left from before. Only those that exist now, so one a widget button starts isn't caught.
    func cleanUpAtLaunch() {
        if var saved = SharedStore.load(), saved.isPlaying {
            saved.isPlaying = false
            saved.updatedAt = Date()
            SharedStore.save(saved)
            WidgetCenter.shared.reloadTimelines(ofKind: WidgetKinds.nowPlaying)
        }
        let leftover = Activity<ListeningActivityAttributes>.activities
        Task {
            for old in leftover where old.id != activity?.id {
                await old.end(nil, dismissalPolicy: .immediate)
            }
        }
    }

    func update(player: PlayerManager) {
        guard let item = player.current else { return }
        let now = Date()
        let snapshot = NowPlayingSnapshot(
            itemId: item.itemId, episodeId: item.episodeId, title: item.title, author: item.author,
            chapter: player.chapters.count > 1 ? player.currentChapter?.title : nil,
            isPlaying: player.isPlaying, position: player.currentTime, duration: item.duration,
            rate: Double(player.playbackRate), updatedAt: now
        )
        SharedStore.save(snapshot)
        let coverChanged = updateCover(itemId: item.itemId, artwork: player.artwork)

        let previous = lastSnapshot
        let meaningful = previous == nil || coverChanged
            || previous?.itemId != snapshot.itemId || previous?.episodeId != snapshot.episodeId
            || previous?.isPlaying != snapshot.isPlaying || previous?.chapter != snapshot.chapter
            || previous?.rate != snapshot.rate
            || abs((previous?.position(at: now) ?? 0) - snapshot.position) > 30 // a seek
        if meaningful || now.timeIntervalSince(lastReload) > 300 {
            WidgetCenter.shared.reloadTimelines(ofKind: WidgetKinds.nowPlaying)
            lastReload = now
        }
        lastSnapshot = snapshot
        updateActivity(player: player, item: item, now: now)
    }

    /// Nothing is loaded any more (stopped, signed out).
    func clear() {
        lastSnapshot = nil
        lastState = nil
        coverItemId = nil
        SharedStore.save(nil)
        removeCover()
        WidgetCenter.shared.reloadTimelines(ofKind: WidgetKinds.nowPlaying)
        let all = Activity<ListeningActivityAttributes>.activities
        activity = nil
        Task { for a in all { await a.end(nil, dismissalPolicy: .immediate) } }
    }

    #if DEBUG
    /// Launch with `-WidgetDemo YES` (debug builds) to fill the widgets and start a Live Activity
    /// with a sample book, for checking their layout without a server.
    func showDemo() {
        let now = Date()
        let snapshot = NowPlayingSnapshot(itemId: "demo", episodeId: nil, title: "A Court of Thorns and Roses",
                                          author: "Sarah J. Maas", chapter: "Chapter 12", isPlaying: true,
                                          position: 18_000, duration: 58_000, rate: 1, updatedAt: now)
        SharedStore.save(snapshot)
        WidgetCenter.shared.reloadTimelines(ofKind: WidgetKinds.nowPlaying)
        let attributes = ListeningActivityAttributes(itemId: "demo", title: snapshot.title, author: snapshot.author)
        let state = ListeningActivityAttributes.ContentState(
            chapter: snapshot.chapter, isPlaying: true,
            chapterStart: now.addingTimeInterval(-600), chapterEnd: now.addingTimeInterval(1500),
            pausedProgress: 0.3, pausedRemaining: 1500, sleepEnds: now.addingTimeInterval(1200))
        activity = try? Activity.request(attributes: attributes, content: ActivityContent(state: state, staleDate: nil))
    }
    #endif

    // MARK: Live Activity

    private func updateActivity(player: PlayerManager, item: NowPlayingItem, now: Date) {
        guard ActivityAuthorizationInfo().areActivitiesEnabled else { return }
        let state = Self.state(for: player, item: item, now: now)
        // Paused, it stays (so resuming from AirPods or the lock screen, where iOS won't let the
        // app start a new one, just updates it) and is marked stale after a while.
        let stale = player.isPlaying ? nil : now.addingTimeInterval(pausedActivityLifetime)
        if player.isPlaying { pausedSince = nil } else if pausedSince == nil { pausedSince = now }

        if let activity, activity.activityState == .active, activity.attributes.itemId == item.itemId,
           activity.attributes.title == item.title {
            guard Self.differs(state, lastState) else { return }
            Task { await activity.update(ActivityContent(state: state, staleDate: stale)) }
            lastState = state
        } else if player.isPlaying {
            // A new book, or the last one was dismissed: start fresh, and close any others.
            let others = Activity<ListeningActivityAttributes>.activities
            Task { for a in others { await a.end(nil, dismissalPolicy: .immediate) } }
            let attributes = ListeningActivityAttributes(itemId: item.itemId, title: item.title, author: item.author)
            activity = try? Activity.request(attributes: attributes, content: ActivityContent(state: state, staleDate: nil))
            lastState = state
        }
    }

    /// When the app comes to the front: bring the Live Activity up to date (or start it, if
    /// playback began in the background), and close it if it's been paused a long time.
    func appBecameActive(player: PlayerManager) {
        if !player.isPlaying, let pausedSince, Date().timeIntervalSince(pausedSince) > pausedActivityLifetime {
            let all = Activity<ListeningActivityAttributes>.activities
            activity = nil
            lastState = nil
            self.pausedSince = nil
            Task { for a in all { await a.end(nil, dismissalPolicy: .immediate) } }
            return
        }
        player.refreshNowPlayingInfo()
    }

    private static func state(for player: PlayerManager, item: NowPlayingItem, now: Date) -> ListeningActivityAttributes.ContentState {
        let chapter = player.chapters.count > 1 ? player.currentChapter : nil
        let start = chapter.map(\.start) ?? 0
        let end = max(start + 1, chapter.map(\.end) ?? item.duration)
        let rate = max(Double(player.playbackRate), 0.1)
        let elapsed = min(max(0, player.currentTime - start), end - start)
        let remaining = max(0, end - player.currentTime)
        let chapterEnd = now.addingTimeInterval(remaining / rate)

        var sleepEnds: Date?
        switch player.sleepTimer {
        case .until(let date): sleepEnds = date
        case .endOfChapter: sleepEnds = chapterEnd
        case nil: break
        }
        return .init(
            chapter: chapter?.title,
            isPlaying: player.isPlaying,
            chapterStart: now.addingTimeInterval(-elapsed / rate),
            chapterEnd: chapterEnd,
            pausedProgress: elapsed / (end - start),
            pausedRemaining: remaining / rate,
            sleepEnds: sleepEnds
        )
    }

    /// Whether an update is worth sending. The dates move with every call, so they count only if
    /// they've drifted by more than a couple of seconds (a seek or a speed change).
    private static func differs(_ a: ListeningActivityAttributes.ContentState, _ b: ListeningActivityAttributes.ContentState?) -> Bool {
        guard let b else { return true }
        return a.chapter != b.chapter || a.isPlaying != b.isPlaying || a.sleepEnds != b.sleepEnds
            || abs(a.chapterStart.timeIntervalSince(b.chapterStart)) > 2
            || abs(a.chapterEnd.timeIntervalSince(b.chapterEnd)) > 2
    }

    // MARK: Cover

    /// Writes the cover into the App Group once per book. Returns whether it changed.
    private func updateCover(itemId: String, artwork: UIImage?) -> Bool {
        if coverItemId == itemId { return false }
        guard let artwork else {
            // A new book whose cover hasn't loaded yet: don't leave the last book's cover showing.
            if coverItemId != nil { removeCover(); coverItemId = nil; return true }
            return false
        }
        coverItemId = itemId
        Self.write(artwork, side: 300, to: SharedStore.coverURL)
        Self.write(artwork, side: 96, to: SharedStore.smallCoverURL)
        return true
    }

    private func removeCover() {
        for url in [SharedStore.coverURL, SharedStore.smallCoverURL].compactMap({ $0 }) {
            try? FileManager.default.removeItem(at: url)
        }
    }

    private static func write(_ image: UIImage, side: CGFloat, to url: URL?) {
        guard let url else { return }
        let format = UIGraphicsImageRendererFormat()
        format.scale = 1
        let size = CGSize(width: side, height: side)
        let scaled = UIGraphicsImageRenderer(size: size, format: format).image { _ in
            image.draw(in: CGRect(origin: .zero, size: size))
        }
        try? scaled.jpegData(compressionQuality: 0.8)?.write(to: url, options: .atomic)
    }
}
#endif
