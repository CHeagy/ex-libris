import Foundation

enum APIError: LocalizedError {
    case notConfigured
    case badURL
    case unauthorized
    case http(Int, String?)

    var errorDescription: String? {
        switch self {
        case .notConfigured: return "Not signed in."
        case .badURL: return "That server address doesn't look right."
        case .unauthorized: return "Your session expired. Please sign in again."
        case .http(let code, let message):
            if let message, !message.isEmpty { return message }
            return code == 401 ? "Wrong username or password." : "Server error (\(code))."
        }
    }
}

/// Talks to the Audiobookshelf REST API and owns the auth tokens.
@MainActor
final class APIClient {
    static let shared = APIClient()

    private(set) var serverURL: URL?
    private var accessToken: String?
    private var refreshToken: String?
    private var refreshTask: Task<Void, Error>?

    /// Called when the refresh token is rejected and the user has to sign in again.
    var onSignedOut: (() -> Void)?

    let session: URLSession = {
        let config = URLSessionConfiguration.default
        config.timeoutIntervalForRequest = 30
        config.waitsForConnectivity = false
        return URLSession(configuration: config, delegate: HTTPSRedirectHandler(), delegateQueue: nil)
    }()

    private init() {
        if let s = UserDefaults.standard.string(forKey: "serverURL") { serverURL = URL(string: s) }
        accessToken = Keychain.get("accessToken")
        refreshToken = Keychain.get("refreshToken")
    }

    var isSignedIn: Bool { serverURL != nil && accessToken != nil }
    var currentAccessToken: String? { accessToken }

    static let deviceId: String = {
        if let id = UserDefaults.standard.string(forKey: "deviceId") { return id }
        let id = UUID().uuidString
        UserDefaults.standard.set(id, forKey: "deviceId")
        return id
    }()

    // MARK: Auth

    /// The server address as typed, tidied up. With no http:// or https://, it's HTTPS.
    static func normalize(_ raw: String) -> URL? {
        var s = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        while s.hasSuffix("/") { s.removeLast() }
        if !hasScheme(s) { s = "https://" + s }
        guard let url = URL(string: s), url.host != nil else { return nil }
        return url
    }

    private static func hasScheme(_ s: String) -> Bool {
        s.lowercased().hasPrefix("http://") || s.lowercased().hasPrefix("https://")
    }

    func login(server: String, username: String, password: String) async throws -> LoginResponse {
        guard var url = Self.normalize(server) else { throw APIError.badURL }
        var req = URLRequest(url: url.appendingPathComponent("login"))
        req.httpMethod = "POST"
        req.setValue("application/json", forHTTPHeaderField: "Content-Type")
        req.setValue("true", forHTTPHeaderField: "x-return-tokens")
        req.httpBody = try JSONEncoder().encode(["username": username, "password": password])
        let data: Data, response: URLResponse
        do {
            (data, response) = try await session.data(for: req)
        } catch let error as URLError where !Self.hasScheme(server) && url.scheme == "https" {
            // No scheme typed and HTTPS didn't answer: the server may only speak plain HTTP.
            guard [.cannotConnectToHost, .secureConnectionFailed, .serverCertificateUntrusted,
                   .serverCertificateHasBadDate, .serverCertificateNotYetValid, .serverCertificateHasUnknownRoot,
                   .cannotFindHost, .timedOut].contains(error.code),
                  let http = Self.normalize("http://" + server) else { throw error }
            url = http
            req.url = url.appendingPathComponent("login")
            (data, response) = try await session.data(for: req)
        }
        try Self.check(response, data)
        let login = try JSONDecoder().decode(LoginResponse.self, from: data)

        // A server that redirected http:// to https:// is saved as https://.
        url = Self.upgraded(url, ifRedirectedTo: response.url) ?? url
        serverURL = url
        UserDefaults.standard.set(url.absoluteString, forKey: "serverURL")
        store(access: login.user.accessToken ?? login.user.token, refresh: login.user.refreshToken)
        return login
    }

    /// `base` with https:// (and the port it redirected to), when a request to it over plain HTTP
    /// ended up at the same host over HTTPS. Nil otherwise.
    static func upgraded(_ base: URL, ifRedirectedTo final: URL?) -> URL? {
        guard base.scheme?.lowercased() == "http", let final, final.scheme?.lowercased() == "https",
              final.host?.lowercased() == base.host?.lowercased(),
              var comps = URLComponents(url: base, resolvingAgainstBaseURL: false) else { return nil }
        comps.scheme = "https"
        comps.port = final.port
        return comps.url
    }

    /// Switches to https:// for good once the server has redirected a request there,
    /// so later requests (and audio streams and covers) go straight to it.
    private func noteRedirect(to final: URL?) {
        guard let serverURL, let https = Self.upgraded(serverURL, ifRedirectedTo: final) else { return }
        self.serverURL = https
        UserDefaults.standard.set(https.absoluteString, forKey: "serverURL")
        // The sign-in screen's remembered address, too.
        if let last = UserDefaults.standard.string(forKey: "lastServer"), Self.normalize(last) == serverURL {
            UserDefaults.standard.set(https.absoluteString, forKey: "lastServer")
        }
    }

    func logout() async {
        if serverURL != nil, let refreshToken {
            var req = URLRequest(url: serverURL!.appendingPathComponent("logout"))
            req.httpMethod = "POST"
            req.setValue(refreshToken, forHTTPHeaderField: "x-refresh-token")
            _ = try? await session.data(for: req)
        }
        store(access: nil, refresh: nil)
    }

    private func store(access: String?, refresh: String?) {
        accessToken = access
        refreshToken = refresh
        Keychain.set(access, for: "accessToken")
        Keychain.set(refresh, for: "refreshToken")
    }

    /// Exchanges the refresh token for a new access token. Concurrent callers share one request.
    func refresh() async throws {
        if let refreshTask { return try await refreshTask.value }
        let task = Task { @MainActor in
            defer { self.refreshTask = nil }
            guard let serverURL = self.serverURL, let token = self.refreshToken else { throw APIError.unauthorized }
            var req = URLRequest(url: serverURL.appendingPathComponent("auth/refresh"))
            req.httpMethod = "POST"
            req.setValue(token, forHTTPHeaderField: "x-refresh-token")
            let (data, response) = try await self.session.data(for: req)
            self.noteRedirect(to: response.url)
            if (response as? HTTPURLResponse)?.statusCode == 401 {
                self.store(access: nil, refresh: nil)
                self.onSignedOut?()
                throw APIError.unauthorized
            }
            try Self.check(response, data)
            let login = try JSONDecoder().decode(LoginResponse.self, from: data)
            self.store(access: login.user.accessToken, refresh: login.user.refreshToken ?? token)
        }
        refreshTask = task
        try await task.value
    }

    // MARK: Requests

    func url(_ path: String, query: [String: String] = [:]) throws -> URL {
        guard let serverURL else { throw APIError.notConfigured }
        var comps = URLComponents(url: serverURL, resolvingAgainstBaseURL: false)!
        let trimmed = path.hasPrefix("/") ? String(path.dropFirst()) : path
        comps.path = (comps.path.hasSuffix("/") ? comps.path : comps.path + "/") + trimmed
        if !query.isEmpty { comps.queryItems = query.map { URLQueryItem(name: $0.key, value: $0.value) } }
        guard let url = comps.url else { throw APIError.badURL }
        return url
    }

    func data(_ method: String = "GET", _ path: String, query: [String: String] = [:], body: Encodable? = nil,
              headers: [String: String] = [:], timeout: TimeInterval? = nil) async throws -> Data {
        let url = try self.url(path, query: query)
        let network = NetworkMonitor.shared
        // While the server is known to be out of reach, give up sooner instead of waiting 30 seconds.
        let timeout = timeout ?? (network.serverReachable ? nil : 8)
        func makeRequest() throws -> URLRequest {
            var req = URLRequest(url: url)
            req.httpMethod = method
            if let timeout { req.timeoutInterval = timeout }
            for (key, value) in headers { req.setValue(value, forHTTPHeaderField: key) }
            if let accessToken { req.setValue("Bearer \(accessToken)", forHTTPHeaderField: "Authorization") }
            if let body {
                req.setValue("application/json", forHTTPHeaderField: "Content-Type")
                req.httpBody = try JSONEncoder().encode(AnyEncodable(body))
            }
            return req
        }

        func load() async throws -> (Data, URLResponse) {
            #if DEBUG
            if NetworkMonitor.simulateOffline { throw URLError(.notConnectedToInternet) }
            #endif
            do {
                let result = try await session.data(for: try makeRequest())
                // A proxy in front of the server answering 502-504 means the server itself is down.
                if let status = (result.1 as? HTTPURLResponse)?.statusCode, (502...504).contains(status) {
                    network.noteServerUnreachable()
                } else {
                    network.noteServerAnswered()
                }
                return result
            } catch {
                if NetworkMonitor.isConnectivityError(error) { network.noteServerUnreachable() }
                throw error
            }
        }

        var (data, response) = try await load()
        noteRedirect(to: response.url)
        if (response as? HTTPURLResponse)?.statusCode == 401, refreshToken != nil {
            try await refresh()
            (data, response) = try await load()
        }
        try Self.check(response, data)
        return data
    }

    /// Reads from the server, keeping a copy on disk. When the server can't be reached, answers
    /// from that copy instead, so pages the app has shown before still open offline.
    /// Pass `cached: false` for answers that must be current (the account and its progress).
    func get<T: Decodable>(_ path: String, query: [String: String] = [:], as: T.Type = T.self,
                           cached: Bool = true) async throws -> T {
        let key = ResponseCache.key(server: serverURL, path: path, query: query)
        func fromCache() -> T? { cached ? cachedValue(path, query: query) : nil }
        // No network at all: don't wait for a request to fail.
        if !NetworkMonitor.shared.hasNetworkPath, let value = fromCache() { return value }
        do {
            let data = try await data("GET", path, query: query)
            let value = try JSONDecoder().decode(T.self, from: data)
            if cached { ResponseCache.shared.store(data, for: key) }
            return value
        } catch where NetworkMonitor.isConnectivityError(error) || Self.isServerDown(error) {
            if let value = fromCache() { return value }
            throw error
        }
    }

    /// The saved copy of a response, without asking the server. Lets screens show what they had
    /// at once while a slow connection catches up.
    func cachedValue<T: Decodable>(_ path: String, query: [String: String] = [:], as: T.Type = T.self) -> T? {
        let key = ResponseCache.key(server: serverURL, path: path, query: query)
        guard let data = ResponseCache.shared.data(for: key) else { return nil }
        return try? JSONDecoder().decode(T.self, from: data)
    }

    /// The server (or the proxy in front of it) failing rather than refusing.
    private static func isServerDown(_ error: Error) -> Bool {
        if case APIError.http(let status, _) = error { return status >= 500 }
        return false
    }

    /// True when the server answers at all. Used to notice the connection coming back.
    func ping() async -> Bool {
        guard let url = try? url("ping") else { return false }
        var req = URLRequest(url: url)
        req.timeoutInterval = 8
        guard let (_, response) = try? await session.data(for: req) else { return false }
        return (response as? HTTPURLResponse).map { (200..<300).contains($0.statusCode) } ?? false
    }

    @discardableResult
    func send(_ method: String, _ path: String, body: Encodable? = nil) async throws -> Data {
        try await data(method, path, body: body)
    }

    private static func check(_ response: URLResponse, _ data: Data) throws {
        guard let http = response as? HTTPURLResponse else { return }
        guard (200..<300).contains(http.statusCode) else {
            if http.statusCode == 401, data.isEmpty { throw APIError.http(401, nil) }
            throw APIError.http(http.statusCode, String(data: data, encoding: .utf8))
        }
    }

    // MARK: Endpoints

    /// Never cached: the server includes the account's API token in this answer, and progress must be current.
    func me() async throws -> User { try await get("api/me", cached: false) }

    /// Changes the signed-in user's password. The server signs out every other device on this
    /// account, and hands this one fresh tokens because it sends its refresh token.
    func changePassword(current: String, new: String) async throws {
        let data = try await data("PATCH", "api/me/password",
                                  body: ["password": current, "newPassword": new],
                                  headers: refreshToken.map { ["x-refresh-token": $0] } ?? [:])
        if let tokens = try? JSONDecoder().decode(PasswordChangeResponse.self, from: data),
           let access = tokens.user?.accessToken {
            store(access: access, refresh: tokens.user?.refreshToken ?? refreshToken)
        }
    }

    func libraries() async throws -> [Library] {
        try await get("api/libraries", as: LibrariesResponse.self).libraries
    }

    func cachedLibraries() -> [Library]? {
        cachedValue("api/libraries", as: LibrariesResponse.self)?.libraries
    }

    func items(libraryId: String, page: Int, limit: Int = 50, sort: String = "media.metadata.title", desc: Bool = false,
               filter: String? = nil) async throws -> LibraryItemsResponse {
        var query = ["limit": "\(limit)", "page": "\(page)", "sort": sort, "desc": desc ? "1" : "0", "minified": "1"]
        if let filter { query["filter"] = filter }
        return try await get("api/libraries/\(libraryId)/items", query: query)
    }

    /// Books in a series, in reading order.
    func seriesBooks(libraryId: String, seriesId: String) async throws -> [LibraryItem] {
        let encoded = Data(seriesId.utf8).base64EncodedString()
        return try await items(libraryId: libraryId, page: 0, limit: 200, sort: "sequence", filter: "series.\(encoded)")
            .results.elements
    }

    /// Deletes a listening-progress record, as if the item had never been started.
    func deleteProgress(id: String) async throws {
        try await send("DELETE", "api/me/progress/\(id)")
    }

    /// Takes a book or episode off Continue Listening and keeps its progress. The server shows it
    /// again by itself once its position changes (you listen to it again).
    /// It's a GET on the server; its answer is the account (with its API token), so it isn't cached.
    func hideFromContinueListening(progressId: String) async throws {
        _ = try await data("GET", "api/me/progress/\(progressId)/remove-from-continue-listening")
    }

    func personalized(libraryId: String) async throws -> [HomeShelf] {
        try await get("api/libraries/\(libraryId)/personalized", query: ["limit": "12"], as: LossyArray<HomeShelf>.self).elements
    }

    func cachedPersonalized(libraryId: String) -> [HomeShelf]? {
        cachedValue("api/libraries/\(libraryId)/personalized", query: ["limit": "12"], as: LossyArray<HomeShelf>.self)?.elements
    }

    func itemsInProgress() async throws -> [LibraryItem] {
        try await get("api/me/items-in-progress", query: ["limit": "25"], as: ItemsInProgressResponse.self).libraryItems.elements
    }

    func cachedItemsInProgress() -> [LibraryItem]? {
        cachedValue("api/me/items-in-progress", query: ["limit": "25"], as: ItemsInProgressResponse.self)?.libraryItems.elements
    }

    func search(libraryId: String, query: String) async throws -> [LibraryItem] {
        try await get("api/libraries/\(libraryId)/search", query: ["q": query, "limit": "25"], as: SearchResponse.self).items
    }

    func item(_ id: String) async throws -> LibraryItem {
        try await get("api/items/\(id)", query: ["expanded": "1"])
    }

    func author(_ id: String, libraryId: String?) async throws -> AuthorDetail {
        var query = ["include": "items"]
        if let libraryId { query["library"] = libraryId }
        return try await get("api/authors/\(id)", query: query)
    }

    /// Saves progress made while offline (no playback session to sync against).
    func updateProgress(itemId: String, episodeId: String?, currentTime: Double, duration: Double) async throws {
        let path = episodeId.map { "api/me/progress/\(itemId)/\($0)" } ?? "api/me/progress/\(itemId)"
        try await send("PATCH", path, body: ProgressBody(
            currentTime: currentTime,
            duration: duration,
            progress: duration > 0 ? min(1, currentTime / duration) : 0
        ))
    }

    /// Saves your place in a book's ebook. Leaves the audio position alone.
    func updateEbookProgress(itemId: String, location: String, progress: Double) async throws {
        struct Body: Encodable { let ebookLocation: String; let ebookProgress: Double }
        try await send("PATCH", "api/me/progress/\(itemId)",
                       body: Body(ebookLocation: location, ebookProgress: min(1, max(0, progress))))
    }

    func coverURL(itemId: String, width: Int = 600) throws -> URL {
        try url("api/items/\(itemId)/cover", query: ["width": "\(width)", "format": "jpeg"])
    }

    func startPlayback(itemId: String, episodeId: String?) async throws -> PlaybackSession {
        let path = episodeId.map { "api/items/\(itemId)/play/\($0)" } ?? "api/items/\(itemId)/play"
        let body = PlayRequest(
            deviceInfo: .init(
                deviceId: Self.deviceId,
                clientName: Device.clientName,
                clientVersion: Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? "1.0",
                manufacturer: "Apple",
                model: Device.model
            ),
            forceDirectPlay: false,
            forceTranscode: false,
            mediaPlayer: "AVPlayer",
            supportedMimeTypes: ["audio/flac", "audio/mpeg", "audio/mp4", "audio/aac", "audio/x-aiff", "audio/x-m4a", "audio/x-m4b", "audio/wav", "audio/x-wav"]
        )
        let data = try await data("POST", path, body: body)
        return try JSONDecoder().decode(PlaybackSession.self, from: data)
    }

    func syncSession(_ id: String, currentTime: Double, timeListened: Double, duration: Double) async throws {
        try await send("POST", "api/session/\(id)/sync", body: SyncBody(currentTime: currentTime, timeListened: timeListened, duration: duration))
    }

    func closeSession(_ id: String, currentTime: Double, timeListened: Double, duration: Double) async throws {
        try await send("POST", "api/session/\(id)/close", body: SyncBody(currentTime: currentTime, timeListened: timeListened, duration: duration))
    }

    /// Closes a session without touching progress: for a device that didn't listen or move.
    /// The server only saves progress when the close request carries a position.
    func closeSessionWithoutProgress(_ id: String) async throws {
        try await send("POST", "api/session/\(id)/close")
    }

    func setFinished(itemId: String, episodeId: String?, finished: Bool) async throws {
        let path = episodeId.map { "api/me/progress/\(itemId)/\($0)" } ?? "api/me/progress/\(itemId)"
        try await send("PATCH", path, body: ["isFinished": finished])
    }
}

// MARK: - Redirects

/// When the server sends plain-HTTP requests on to HTTPS (a 301 or 308 to the same host), sends the
/// request again unchanged. URLSession on its own would turn a redirected POST into a GET without
/// its body, which breaks starting playback, syncing progress and signing in.
private final class HTTPSRedirectHandler: NSObject, URLSessionTaskDelegate {
    func urlSession(_ session: URLSession, task: URLSessionTask, willPerformHTTPRedirection response: HTTPURLResponse,
                    newRequest request: URLRequest, completionHandler: @escaping (URLRequest?) -> Void) {
        guard let original = task.originalRequest, let from = original.url, let to = request.url,
              from.scheme?.lowercased() == "http", to.scheme?.lowercased() == "https",
              from.host?.lowercased() == to.host?.lowercased() else {
            return completionHandler(request)
        }
        var resent = original // same method, body and headers (including Authorization)
        resent.url = to
        completionHandler(resent)
    }
}

// MARK: - Request bodies

private struct PlayRequest: Encodable {
    struct DeviceInfo: Encodable {
        let deviceId, clientName, clientVersion, manufacturer, model: String
    }
    let deviceInfo: DeviceInfo
    let forceDirectPlay: Bool
    let forceTranscode: Bool
    let mediaPlayer: String
    let supportedMimeTypes: [String]
}

private struct PasswordChangeResponse: Decodable {
    struct Tokens: Decodable {
        let accessToken: String?
        let refreshToken: String?
    }
    let user: Tokens?
}

private struct ProgressBody: Encodable {
    let currentTime: Double
    let duration: Double
    let progress: Double
}

private struct SyncBody: Encodable {
    let currentTime: Double
    let timeListened: Double
    let duration: Double
}

private struct AnyEncodable: Encodable {
    let value: Encodable
    init(_ value: Encodable) { self.value = value }
    func encode(to encoder: Encoder) throws { try value.encode(to: encoder) }
}
