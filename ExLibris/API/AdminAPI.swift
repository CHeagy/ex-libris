import Foundation

// Server administration (admin and root accounts only): library scans, users,
// listening sessions and backups. Shapes follow Audiobookshelf 2.38.

// MARK: - Models

struct AdminUser: Decodable, Identifiable, Hashable {
    let id: String
    let username: String
    let email: String?
    let type: String
    let isActive: Bool
    let isLocked: Bool?
    /// Milliseconds since 1970.
    let lastSeen: Double?
    let createdAt: Double?
    let permissions: Permissions?

    var isRoot: Bool { type == "root" }
    var lastSeenDate: Date? { lastSeen.map { Date(timeIntervalSince1970: $0 / 1000) } }

    struct Permissions: Decodable, Hashable {
        var download: Bool?
        var update: Bool?
        var delete: Bool?
        var upload: Bool?
        var accessExplicitContent: Bool?
    }

    static func typeLabel(_ type: String) -> String {
        switch type {
        case "root": "Root"
        case "admin": "Admin"
        case "guest": "Guest"
        default: "User"
        }
    }
}

private struct UsersResponse: Decodable { let users: [AdminUser] }

/// Fields an admin can set on a user. Nil fields are left out of the request, so they stay unchanged.
struct UserChanges: Encodable {
    var username: String?
    var password: String?
    var type: String?
    var isActive: Bool?
    var permissions: [String: Bool]?
}

struct ListeningSession: Decodable, Identifiable, Hashable {
    struct UserRef: Decodable, Hashable { let id: String; let username: String }
    struct Device: Decodable, Hashable {
        let clientName: String?
        let deviceName: String?
        let osName: String?
        let model: String?
        let manufacturer: String?
        let browserName: String?
    }

    let id: String
    let user: UserRef?
    let displayTitle: String?
    let displayAuthor: String?
    let libraryItemId: String?
    let episodeId: String?
    /// Seconds listened in this session.
    let timeListening: Double?
    /// Where in the book the session started and where it was last, in seconds.
    let startTime: Double?
    let currentTime: Double?
    let duration: Double?
    /// Milliseconds since 1970.
    let startedAt: Double?
    let updatedAt: Double?
    let deviceInfo: Device?

    var updatedDate: Date? { (updatedAt ?? startedAt).map { Date(timeIntervalSince1970: $0 / 1000) } }

    var deviceDescription: String {
        guard let d = deviceInfo else { return "" }
        let client = d.clientName ?? ""
        let device = d.deviceName ?? [d.manufacturer, d.model].compactMap { $0 }.joined(separator: " ")
        let browser = d.browserName.map { "\($0) on \(d.osName ?? "")" }
        return [client, device.isEmpty ? (browser ?? "") : device]
            .filter { !$0.isEmpty }.joined(separator: " · ")
    }
}

struct SessionsPage: Decodable {
    let total: Int
    let numPages: Int
    let page: Int
    let sessions: LossyArray<ListeningSession>
}

struct ServerBackup: Decodable, Identifiable, Hashable {
    let id: String
    let filename: String?
    let fileSize: Int64?
    /// Milliseconds since 1970.
    let createdAt: Double?
    let serverVersion: String?

    var createdDate: Date? { createdAt.map { Date(timeIntervalSince1970: $0 / 1000) } }
}

private struct BackupsResponse: Decodable { let backups: [ServerBackup] }

// MARK: - Endpoints

extension APIClient {
    // Admin answers are never cached on disk: the user list carries other accounts' API tokens,
    // and sessions carry devices and IP addresses.

    /// Starts a scan for new and changed files. The server answers at once and scans in the background.
    func scanLibrary(_ id: String, force: Bool = false) async throws {
        _ = try await data("POST", "api/libraries/\(id)/scan", query: force ? ["force": "1"] : [:])
    }

    func users() async throws -> [AdminUser] {
        let response: UsersResponse = try await get("api/users", cached: false)
        return response.users
    }

    func createUser(username: String, password: String, type: String, permissions: [String: Bool]) async throws {
        struct Body: Encodable {
            let username: String
            let password: String
            let type: String
            let isActive = true // the server creates disabled accounts unless told otherwise
            let permissions: [String: Bool]
        }
        try await send("POST", "api/users", body: Body(username: username, password: password, type: type, permissions: permissions))
    }

    func updateUser(_ id: String, _ changes: UserChanges) async throws {
        try await send("PATCH", "api/users/\(id)", body: changes)
    }

    func deleteUser(_ id: String) async throws {
        try await send("DELETE", "api/users/\(id)")
    }

    /// Listening sessions for every user, newest first.
    func listeningSessions(page: Int, userId: String? = nil, perPage: Int = 50) async throws -> SessionsPage {
        var query = ["page": "\(page)", "itemsPerPage": "\(perPage)", "sort": "updatedAt", "desc": "1"]
        if let userId { query["user"] = userId }
        return try await get("api/sessions", query: query, cached: false)
    }

    func deleteSessions(_ ids: [String]) async throws {
        try await send("POST", "api/sessions/batch/delete", body: ["sessions": ids])
    }

    func backups() async throws -> [ServerBackup] {
        let response: BackupsResponse = try await get("api/backups", cached: false)
        return response.backups
    }

    /// Runs a backup and waits for it to finish, which can take a few minutes on a big library.
    func createBackup() async throws {
        _ = try await data("POST", "api/backups", timeout: 600)
    }

    func deleteBackup(_ id: String) async throws {
        try await send("DELETE", "api/backups/\(id)")
    }
}
