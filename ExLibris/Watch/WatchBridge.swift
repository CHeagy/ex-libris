#if os(iOS)
import UIKit
import WatchConnectivity

@MainActor
final class WatchBridge: NSObject {
    static let shared = WatchBridge()

    private let session: WCSession? = WCSession.isSupported() ? WCSession.default : nil
    private var lastSent: WatchContext?
    private var lastComplication: WatchContext?
    private var pendingPush: Task<Void, Never>?

    func activate() {
        guard let session, session.delegate == nil else { return }
        session.delegate = self
        session.activate()
        NotificationCenter.default.addObserver(forName: .exLibrisAuthChanged, object: nil, queue: .main) { _ in
            MainActor.assumeIsolated { WatchBridge.shared.schedulePush() }
        }
    }

    func update(player: PlayerManager) { schedulePush() }

    func clear() { schedulePush() }

    // MARK: Sending

    private func schedulePush() {
        pendingPush?.cancel()
        pendingPush = Task {
            try? await Task.sleep(for: .milliseconds(250))
            guard !Task.isCancelled else { return }
            push(Self.context())
        }
    }

    private var canSend: Bool {
        guard let session, session.activationState == .activated else { return false }
        return session.isPaired && session.isWatchAppInstalled
    }

    private func push(_ context: WatchContext, force: Bool = false) {
        guard let session, canSend else { return }
        guard force || Self.differs(context, lastSent) else { return }
        guard let data = WatchLink.encode(context) else { return }
        lastSent = context
        try? session.updateApplicationContext([WatchLink.contextKey: data])
        if session.isReachable {
            session.sendMessageData(data, replyHandler: nil, errorHandler: nil)
        }
        if session.isComplicationEnabled, session.remainingComplicationUserInfoTransfers > 0,
           Self.complicationDiffers(context, lastComplication) {
            session.transferCurrentComplicationUserInfo([WatchLink.contextKey: data])
            lastComplication = context
        }
    }

    // MARK: State

    static func context() -> WatchContext {
        WatchContext(
            sentAt: Date(),
            isSignedIn: AppModel.shared.isSignedIn,
            player: playerState(),
            rates: PlayerManager.rates.map { Double($0) },
            sleepMinutes: SleepTimerItems.minutes,
            skipForward: PlayerManager.skipForwardInterval,
            skipBackward: PlayerManager.skipBackwardInterval
        )
    }

    private static func playerState() -> WatchPlayerState? {
        let player = PlayerManager.shared
        guard let item = player.current else { return nil }
        let chapters = player.chapters.count > 1
            ? player.chapters.map { WatchChapter(id: $0.id, title: $0.title, start: $0.start, end: $0.end) }
            : []
        let rate = max(Double(player.playbackRate), 0.1)
        var sleepEnds: Date?
        var atChapterEnd = false
        switch player.sleepTimer {
        case .until(let date): sleepEnds = date
        case .endOfChapter(let end):
            sleepEnds = Date().addingTimeInterval(max(0, end - player.currentTime) / rate)
            atChapterEnd = true
        case nil: break
        }
        return WatchPlayerState(
            itemId: item.itemId, episodeId: item.episodeId, title: item.title, author: item.author,
            chapters: chapters, isPlaying: player.isPlaying, position: player.currentTime,
            duration: item.duration, rate: rate, updatedAt: Date(),
            sleepEnds: sleepEnds, sleepAtChapterEnd: atChapterEnd,
            canBookmark: item.episodeId == nil
        )
    }

    private static func differs(_ a: WatchContext, _ b: WatchContext?) -> Bool {
        guard let b else { return true }
        let now = Date()
        if let pa = a.player, let pb = b.player, abs(pa.position(at: now) - pb.position(at: now)) > 2 { return true }
        if let pa = a.player, let pb = b.player,
           abs((pa.sleepEnds ?? .distantPast).timeIntervalSince(pb.sleepEnds ?? .distantPast)) > 2 { return true }
        return a.withoutClock != b.withoutClock
    }

    private static func complicationDiffers(_ a: WatchContext, _ b: WatchContext?) -> Bool {
        guard let b else { return true }
        let pa = a.player, pb = b.player
        if a.isSignedIn != b.isSignedIn || pa?.itemId != pb?.itemId || pa?.episodeId != pb?.episodeId
            || pa?.isPlaying != pb?.isPlaying || pa?.rate != pb?.rate { return true }
        let now = Date()
        return abs((pa?.position(at: now) ?? 0) - (pb?.position(at: now) ?? 0)) > 60
    }

    // MARK: Requests from the Watch

    private func handle(_ request: WatchRequest) async -> WatchReply {
        var reply = WatchReply()
        let player = PlayerManager.shared
        let errorBefore = player.errorMessage

        switch request {
        case .refresh:
            break
        case .togglePlay:
            if player.current != nil {
                let wasPlaying = player.isPlaying
                player.togglePlayPause()
                await settle(playing: !wasPlaying)
            } else if AppModel.shared.isSignedIn, let latest = await RecentListening.mostRecent() {
                await player.play(itemId: latest.itemId, episodeId: latest.episodeId)
                await settle(playing: true)
            } else {
                reply.error = AppModel.shared.isSignedIn ? "There's nothing in progress to resume." : nil
            }
        case .skipForward: player.skipForward()
        case .skipBackward: player.skipBackward()
        case .previousChapter: player.previousChapter()
        case .nextChapter: player.nextChapter()
        case .seek(let time): player.seek(to: time)
        case .setRate(let rate): player.setRate(Float(rate))
        case .sleep(let minutes): player.setSleepTimer(minutes: minutes)
        case .sleepAtChapterEnd: player.setSleepTimerEndOfChapter()
        case .addBookmark:
            reply.bookmarkTitle = BookmarkStore.shared.addAtCurrentPosition()?.title
        case .play(let itemId, let episodeId):
            await player.play(itemId: itemId, episodeId: episodeId)
            await settle(playing: true)
        case .continueListening:
            reply.shelf = await continueListening()
        case .cover(let itemId, let side):
            if let image = await ImageCache.shared.cover(itemId: itemId) {
                reply.cover = Self.jpeg(image, side: side)
            }
        }

        if let message = player.errorMessage, message != errorBefore {
            reply.error = message
            player.errorMessage = nil
        }
        let context = Self.context()
        reply.context = context
        pendingPush?.cancel()
        push(context)
        return reply
    }

    private func settle(playing: Bool) async {
        let player = PlayerManager.shared
        for _ in 0..<30 where player.current != nil && player.isPlaying != playing {
            try? await Task.sleep(for: .milliseconds(50))
        }
    }

    private func continueListening() async -> [WatchShelfItem] {
        let limit = 25
        let model = AppModel.shared
        let downloads = DownloadManager.shared
        guard NetworkMonitor.shared.isOnline, let items = try? await APIClient.shared.itemsInProgress(),
              NetworkMonitor.shared.isOnline else {
            return downloads.completed.prefix(limit).map { record in
                var progress = model.progress(itemId: record.itemId, episodeId: record.episodeId).map(\.progress)
                if progress == nil, let local = LocalProgressStore.shared.entry(itemId: record.itemId, episodeId: record.episodeId),
                   local.duration > 0 {
                    progress = min(1, local.currentTime / local.duration)
                }
                return WatchShelfItem(itemId: record.itemId, episodeId: record.episodeId, title: record.title,
                                      subtitle: record.podcastTitle ?? record.author, progress: progress, isDownloaded: true)
            }
        }
        return model.continueListening(items)
            .filter { $0.isPodcast ? $0.recentEpisode != nil : $0.media.hasAudio }
            .prefix(limit).map { item in
            let episode = item.recentEpisode
            let progress = model.progress(itemId: item.id, episodeId: episode?.id)
            return WatchShelfItem(
                itemId: item.id, episodeId: episode?.id,
                title: episode?.displayTitle ?? item.title,
                subtitle: episode != nil ? item.title : item.author,
                progress: progress.flatMap { $0.isFinished ? nil : $0.progress },
                isDownloaded: downloads.isDownloaded(itemId: item.id, episodeId: episode?.id)
            )
        }
    }

    private static func jpeg(_ image: UIImage, side: Int) -> Data? {
        let side = CGFloat(min(max(side, 40), 400))
        let format = UIGraphicsImageRendererFormat()
        format.scale = 1
        let size = CGSize(width: side, height: side)
        let fill = max(side / max(image.size.width, 1), side / max(image.size.height, 1))
        let drawn = CGSize(width: image.size.width * fill, height: image.size.height * fill)
        let scaled = UIGraphicsImageRenderer(size: size, format: format).image { _ in
            image.draw(in: CGRect(x: (side - drawn.width) / 2, y: (side - drawn.height) / 2,
                                  width: drawn.width, height: drawn.height))
        }
        return scaled.jpegData(compressionQuality: 0.75)
    }
}

// MARK: - WCSessionDelegate

extension WatchBridge: WCSessionDelegate {
    nonisolated func session(_ session: WCSession, activationDidCompleteWith state: WCSessionActivationState, error: Error?) {
        Task { @MainActor in self.push(Self.context(), force: true) }
    }

    nonisolated func sessionDidBecomeInactive(_ session: WCSession) {}

    nonisolated func sessionDidDeactivate(_ session: WCSession) {
        session.activate()
    }

    nonisolated func sessionWatchStateDidChange(_ session: WCSession) {
        Task { @MainActor in
            self.lastComplication = nil
            self.push(Self.context(), force: true)
        }
    }

    nonisolated func sessionReachabilityDidChange(_ session: WCSession) {
        guard session.isReachable else { return }
        Task { @MainActor in self.push(Self.context(), force: true) }
    }

    nonisolated func session(_ session: WCSession, didReceiveMessageData messageData: Data,
                             replyHandler: @escaping (Data) -> Void) {
        Task { @MainActor in
            guard let request = WatchLink.decode(WatchRequest.self, from: messageData) else {
                replyHandler(WatchLink.encode(WatchReply(error: "Update Ex Libris on your iPhone.")) ?? Data())
                return
            }
            let reply = await self.handle(request)
            replyHandler(WatchLink.encode(reply) ?? Data())
        }
    }
}

private extension WatchContext {
    var withoutClock: WatchContext {
        var copy = self
        copy.sentAt = .distantPast
        copy.player?.position = 0
        copy.player?.updatedAt = .distantPast
        copy.player?.sleepEnds = nil
        return copy
    }
}
#endif
