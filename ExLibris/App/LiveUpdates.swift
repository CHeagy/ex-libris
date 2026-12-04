import Foundation
import os

private let liveLog = Logger(subsystem: "in.lyfa.exlibris", category: "live")

/// The server's live connection (the one the Audiobookshelf web app uses), so changes made on other
/// devices show up here without a refresh: listening and reading progress, bookmarks, edited and
/// new books, collections, playlists and libraries.
///
/// The server speaks Socket.IO, which is a small layer over a WebSocket: "0{…}" opens the
/// connection, "2" is the server's ping (answered with "3"), "40" joins the default namespace, and
/// events arrive as `42["name", data]`. After joining, the app sends its access token in an "auth"
/// event; the server answers "init", or "auth_failed" if the token has expired.
///
/// Connected while the app is in use and signed in (on the iPhone, while it's in the foreground);
/// it reconnects by itself after a dropped connection, backing off up to a minute. After a gap it
/// reloads progress, since events sent meanwhile are lost.
@MainActor
final class LiveUpdates {
    static let shared = LiveUpdates()

    private var task: URLSessionWebSocketTask?
    /// Bumped for each connection, so callbacks from an old one are ignored.
    private var generation = 0
    private var wanted = false
    private var attempts = 0
    private var reconnectTask: Task<Void, Never>?
    private var watchdog: Task<Void, Never>?
    private var pingTimeout: TimeInterval = 45
    private var userId: String?
    private var authRetried = false
    /// Whether a connection has worked before, so the next one knows it may have missed events.
    private var hadConnection = false

    private let session = URLSession(configuration: .default)

    // MARK: Connecting

    /// Connects if signed in and not already connected. Safe to call often.
    func start() {
        wanted = true
        guard task == nil, APIClient.shared.isSignedIn else { return }
        connect()
    }

    /// Disconnects and stays disconnected until `start`.
    func stop() {
        wanted = false
        reconnectTask?.cancel()
        reconnectTask = nil
        close()
        attempts = 0
    }

    /// After the network comes back: try now rather than waiting out the back-off.
    func reconnectNow() {
        guard wanted else { return }
        reconnectTask?.cancel()
        reconnectTask = nil
        attempts = 0
        if task == nil { connect() }
    }

    private func connect() {
        guard let url = socketURL() else { return }
        generation += 1
        let current = generation
        authRetried = false
        let task = session.webSocketTask(with: url)
        self.task = task
        task.resume()
        liveLog.info("connecting")
        receive(on: task, generation: current)
        armWatchdog(generation: current)
    }

    private func close() {
        generation += 1
        watchdog?.cancel()
        watchdog = nil
        task?.cancel(with: .normalClosure, reason: nil)
        task = nil
    }

    /// The connection dropped: try again after a pause that grows with each failure.
    private func dropped() {
        close()
        guard wanted, APIClient.shared.isSignedIn else { return }
        attempts += 1
        let delay = min(60, pow(2, Double(min(attempts, 6))))
        liveLog.info("disconnected; retrying in \(delay, privacy: .public)s")
        reconnectTask?.cancel()
        reconnectTask = Task { [weak self] in
            try? await Task.sleep(for: .seconds(delay))
            guard let self, !Task.isCancelled, self.wanted, self.task == nil else { return }
            self.connect()
        }
    }

    /// `wss://server/socket.io/?EIO=4&transport=websocket`, under the server's own path if it has one.
    private func socketURL() -> URL? {
        guard let server = APIClient.shared.serverURL,
              var components = URLComponents(url: server.appendingPathComponent("socket.io/"), resolvingAgainstBaseURL: false)
        else { return nil }
        components.scheme = components.scheme == "http" ? "ws" : "wss"
        components.queryItems = [URLQueryItem(name: "EIO", value: "4"), URLQueryItem(name: "transport", value: "websocket")]
        return components.url
    }

    /// The server pings every 25 seconds or so; if nothing arrives for longer than it promised, the
    /// connection is dead even if the system hasn't noticed.
    private func armWatchdog(generation current: Int) {
        watchdog?.cancel()
        let timeout = pingTimeout
        watchdog = Task { [weak self] in
            try? await Task.sleep(for: .seconds(timeout))
            guard let self, !Task.isCancelled, self.generation == current else { return }
            liveLog.info("no ping from the server")
            self.dropped()
        }
    }

    // MARK: Reading

    private func receive(on task: URLSessionWebSocketTask, generation current: Int) {
        task.receive { [weak self] result in
            Task { @MainActor in
                guard let self, self.generation == current else { return }
                switch result {
                case .success(.string(let text)):
                    self.handle(packet: text, generation: current)
                    self.receive(on: task, generation: current)
                case .success:
                    self.receive(on: task, generation: current) // binary: not used by these events
                case .failure:
                    self.dropped()
                }
            }
        }
    }

    private func send(_ text: String) {
        task?.send(.string(text)) { _ in }
    }

    private func emit(_ event: String, _ value: Any) {
        guard let data = try? JSONSerialization.data(withJSONObject: [event, value], options: [.fragmentsAllowed]),
              let json = String(data: data, encoding: .utf8) else { return }
        send("42" + json)
    }

    private func handle(packet: String, generation current: Int) {
        armWatchdog(generation: current)
        guard let type = packet.first else { return }
        let body = packet.dropFirst()
        switch type {
        case "0": // open: learn the ping timing, then join the default namespace
            if let data = body.data(using: .utf8),
               let open = try? JSONSerialization.jsonObject(with: data) as? [String: Any] {
                let interval = (open["pingInterval"] as? Double ?? 25000) / 1000
                let timeout = (open["pingTimeout"] as? Double ?? 20000) / 1000
                pingTimeout = interval + timeout + 5
                armWatchdog(generation: current)
            }
            send("40")
        case "2":
            send("3")
        case "1":
            dropped()
        case "4":
            handleSocketIO(body)
        default:
            break
        }
    }

    private func handleSocketIO(_ body: Substring) {
        guard let kind = body.first else { return }
        switch kind {
        case "0": // joined
            authenticate()
        case "1", "4": // left, or refused
            dropped()
        case "2":
            // `2["name", data]`, possibly with an acknowledgement number before the bracket.
            guard let start = body.firstIndex(of: "["),
                  let data = body[start...].data(using: .utf8),
                  let array = try? JSONSerialization.jsonObject(with: data) as? [Any],
                  let name = array.first as? String else { return }
            let payload = array.count > 1 ? array[1] : nil
            handleEvent(name, payload)
        default:
            break
        }
    }

    private func authenticate() {
        guard let token = APIClient.shared.currentAccessToken else { return stop() }
        emit("auth", token)
    }

    // MARK: Events

    private func handleEvent(_ name: String, _ payload: Any?) {
        switch name {
        case "init":
            let dict = payload as? [String: Any]
            userId = dict?["userId"] as? String
            attempts = 0
            liveLog.info("connected")
            if hadConnection {
                // Back after a gap: anything sent meanwhile was missed.
                Task { await AppModel.shared.refreshProgress() }
                LiveRefresh.shared.schedule([.home, .library, .lists])
            }
            hadConnection = true

        case "auth_failed":
            // Usually the hour-long access token ran out: get a new one and try once more.
            guard !authRetried else { return stop() }
            authRetried = true
            Task {
                do {
                    try await APIClient.shared.refresh()
                    self.authenticate()
                } catch {
                    self.stop()
                }
            }

        case "user_item_progress_updated":
            // Sent for every sync, this device's own included.
            guard let dict = payload as? [String: Any],
                  let progress: MediaProgress = decode(dict["data"]) else { return }
            let own = (dict["sessionId"] as? String).map { $0 == PlayerManager.shared.serverSessionId } ?? false
            if AppModel.shared.applyLiveProgress(progress), !own {
                LiveRefresh.shared.schedule([.home])
            }

        case "user_updated":
            // Your account as /api/me gives it: progress, bookmarks and permissions. An admin also
            // gets this for users they edit, so only your own counts.
            guard let user: User = decode(payload), user.id == userId else { return }
            if AppModel.shared.applyLiveAccount(user) { LiveRefresh.shared.schedule([.home]) }

        case "item_updated":
            guard let id = (payload as? [String: Any])?["id"] as? String else { return }
            Task { await ImageCache.shared.refreshCoverIfShown(itemId: id) }
            NotificationCenter.default.post(name: .exLibrisItemChanged, object: id)
            LiveRefresh.shared.schedule([.home])

        case "items_updated":
            for case let item as [String: Any] in payload as? [Any] ?? [] {
                if let id = item["id"] as? String { NotificationCenter.default.post(name: .exLibrisItemChanged, object: id) }
            }
            LiveRefresh.shared.schedule([.home])

        case "item_added", "items_added", "item_removed", "episode_added":
            LiveRefresh.shared.schedule([.home, .library])

        case "collection_added", "collection_updated", "collection_removed",
             "playlist_added", "playlist_updated", "playlist_removed":
            LiveRefresh.shared.schedule([.lists])

        case "library_added", "library_updated", "library_removed":
            Task { await AppModel.shared.loadLibraries() }

        default:
            break
        }
    }

    private func decode<T: Decodable>(_ value: Any?) -> T? {
        guard let value, let data = try? JSONSerialization.data(withJSONObject: value) else { return nil }
        return try? JSONDecoder().decode(T.self, from: data)
    }
}

extension Notification.Name {
    /// Books were added to or removed from a library on the server.
    static let exLibrisLibraryChanged = Notification.Name("exLibrisLibraryChanged")
}

/// Gathers the reloads live events call for, so a burst (a library scan, say) reloads each screen
/// once, a couple of seconds after the last event.
@MainActor
final class LiveRefresh {
    static let shared = LiveRefresh()

    enum Target { case home, library, lists }

    private var pending: Set<Target> = []
    private var timer: Task<Void, Never>?

    func schedule(_ targets: Set<Target>) {
        pending.formUnion(targets)
        timer?.cancel()
        timer = Task { [weak self] in
            try? await Task.sleep(for: .seconds(2))
            guard let self, !Task.isCancelled else { return }
            self.fire()
        }
    }

    private func fire() {
        let targets = pending
        pending = []
        // Home, CarPlay, and the collection and playlist pages reload on this.
        if targets.contains(.home) || targets.contains(.library) {
            NotificationCenter.default.post(name: .exLibrisProgressChanged, object: nil)
        }
        if targets.contains(.library) {
            NotificationCenter.default.post(name: .exLibrisLibraryChanged, object: nil)
        }
        if targets.contains(.lists) {
            Task {
                await CollectionsModel.shared.load()
                await PlaylistsModel.shared.load()
            }
        }
    }
}
