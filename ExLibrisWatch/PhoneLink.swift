import Observation
import UIKit
import WatchConnectivity
import WatchKit
import WidgetKit

/// The Watch end of the remote: holds what the phone last said and sends it requests. The phone
/// does all the work (and all the talking to the server); this only shows and asks.
@MainActor
@Observable
final class PhoneLink: NSObject {
    static let shared = PhoneLink()

    /// The phone's latest state, or nil before it has sent any.
    private(set) var context: WatchContext?
    /// Whether the iPhone is in range. The phone app doesn't need to be open: a message starts
    /// it in the background.
    private(set) var isReachable = false
    /// Continue Listening, as of the last time it was asked for.
    private(set) var shelf: [WatchShelfItem]?
    /// Play or pause as just pressed, shown until the phone confirms (or refuses).
    private(set) var pendingPlaying: Bool?
    var errorMessage: String?
    /// "Bookmarked Chapter 12", shown briefly.
    var notice: String?

    private let session: WCSession? = WCSession.isSupported() ? WCSession.default : nil
    @ObservationIgnored private var covers: [String: UIImage] = [:]
    @ObservationIgnored private var coverLoads: [String: Task<UIImage?, Never>] = [:]

    func activate() {
        guard let session, session.delegate == nil else { return }
        session.delegate = self
        session.activate()
    }

    var player: WatchPlayerState? { context?.player }

    var isPlaying: Bool { pendingPlaying ?? player?.isPlaying ?? false }

    // MARK: Requests

    /// Sends a request and applies the context that comes back. Returns nil if the phone
    /// couldn't be reached (and says so).
    @discardableResult
    func send(_ request: WatchRequest, quietly: Bool = false) async -> WatchReply? {
        guard let session, session.activationState == .activated, let data = WatchLink.encode(request) else { return nil }
        guard session.isReachable else {
            if !quietly { fail("Can't reach your iPhone. Make sure it's nearby with Bluetooth on.") }
            return nil
        }
        let response: Data? = await withCheckedContinuation { continuation in
            session.sendMessageData(data, replyHandler: { continuation.resume(returning: $0) },
                                    errorHandler: { _ in continuation.resume(returning: nil) })
        }
        guard let reply = WatchLink.decode(WatchReply.self, from: response) else {
            if !quietly { fail("Your iPhone didn't answer. Try again, or open Ex Libris on your iPhone.") }
            return nil
        }
        if let context = reply.context { apply(context) }
        if let message = reply.error, !quietly { fail(message) }
        return reply
    }

    func refresh() async {
        await send(.refresh, quietly: true)
    }

    func togglePlay() async {
        WKInterfaceDevice.current().play(.click)
        pendingPlaying = !isPlaying
        defer { pendingPlaying = nil }
        await send(.togglePlay)
    }

    func play(_ item: WatchShelfItem) async {
        WKInterfaceDevice.current().play(.start)
        await send(.play(itemId: item.itemId, episodeId: item.episodeId))
    }

    func addBookmark() async {
        guard let reply = await send(.addBookmark) else { return }
        if let title = reply.bookmarkTitle {
            WKInterfaceDevice.current().play(.success)
            show(notice: "Bookmarked \(title)")
        }
    }

    func loadShelf() async {
        if let items = await send(.continueListening, quietly: shelf != nil)?.shelf { shelf = items }
    }

    /// A cover from the phone, kept on the Watch so each one is fetched once.
    func cover(itemId: String, side: Int) async -> UIImage? {
        let key = "\(itemId)-\(side)"
        if let image = covers[key] { return image }
        if let task = coverLoads[key] { return await task.value }
        let file = Self.coverDirectory.appendingPathComponent("\(key.replacingOccurrences(of: "/", with: "_")).jpg")
        let task = Task<UIImage?, Never> { @MainActor in
            if let image = UIImage(contentsOfFile: file.path) { return image }
            guard let data = await self.send(.cover(itemId: itemId, side: side), quietly: true)?.cover,
                  let image = UIImage(data: data) else { return nil }
            try? data.write(to: file, options: .atomic)
            return image
        }
        coverLoads[key] = task
        let image = await task.value
        coverLoads[key] = nil
        if let image { covers[key] = image }
        return image
    }

    private static let coverDirectory: URL = {
        let dir = FileManager.default.urls(for: .cachesDirectory, in: .userDomainMask)[0]
            .appendingPathComponent("covers", isDirectory: true)
        try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        return dir
    }()

    private func fail(_ message: String) {
        WKInterfaceDevice.current().play(.failure)
        errorMessage = message
    }

    private func show(notice: String) {
        self.notice = notice
        Task {
            try? await Task.sleep(for: .seconds(2.5))
            if self.notice == notice { self.notice = nil }
        }
    }

    // MARK: State from the phone

    private func apply(_ new: WatchContext) {
        // Messages can overtake each other; keep the newest.
        if let context, context.sentAt > new.sentAt { return }
        let old = context
        context = new
        if !new.isSignedIn { shelf = nil }
        updateComplications(old: old)
    }

    /// The complications read what's playing from the App Group, like the iPhone's widgets.
    private func updateComplications(old: WatchContext?) {
        let snapshot = context?.isSignedIn == true ? context?.player?.snapshot : nil
        SharedStore.save(snapshot)
        let a = old?.player, b = context?.player
        let now = Date()
        let changed = old == nil || a?.itemId != b?.itemId || a?.episodeId != b?.episodeId
            || a?.isPlaying != b?.isPlaying || a?.rate != b?.rate || a?.title != b?.title
            || abs((a?.position(at: now) ?? 0) - (b?.position(at: now) ?? 0)) > 30
        if changed { WidgetCenter.shared.reloadTimelines(ofKind: WidgetKinds.nowPlaying) }
    }

    private func applyReceived(_ data: Data?) {
        if let context = WatchLink.decode(WatchContext.self, from: data) { apply(context) }
    }

    /// When the phone wakes the Watch app in the background for a complication update: take what
    /// it sent before the system suspends the app again.
    func receivePending() async {
        activate()
        for _ in 0..<50 {
            guard let session, session.activationState != .activated || session.hasContentPending else { return }
            try? await Task.sleep(for: .milliseconds(100))
        }
    }
}

// MARK: - WCSessionDelegate

extension PhoneLink: WCSessionDelegate {
    nonisolated func session(_ session: WCSession, activationDidCompleteWith state: WCSessionActivationState, error: Error?) {
        let saved = session.receivedApplicationContext[WatchLink.contextKey] as? Data
        let reachable = session.isReachable
        Task { @MainActor in
            self.applyReceived(saved)
            self.isReachable = reachable
            if reachable { await self.refresh() }
        }
    }

    nonisolated func sessionReachabilityDidChange(_ session: WCSession) {
        let reachable = session.isReachable
        Task { @MainActor in
            self.isReachable = reachable
            if reachable { await self.refresh() }
        }
    }

    nonisolated func session(_ session: WCSession, didReceiveApplicationContext applicationContext: [String: Any]) {
        let data = applicationContext[WatchLink.contextKey] as? Data
        Task { @MainActor in self.applyReceived(data) }
    }

    /// Complication updates from the phone (`transferCurrentComplicationUserInfo`).
    nonisolated func session(_ session: WCSession, didReceiveUserInfo userInfo: [String: Any]) {
        let data = userInfo[WatchLink.contextKey] as? Data
        Task { @MainActor in self.applyReceived(data) }
    }

    /// Live updates while the Watch app is open.
    nonisolated func session(_ session: WCSession, didReceiveMessageData messageData: Data) {
        Task { @MainActor in self.applyReceived(messageData) }
    }
}
