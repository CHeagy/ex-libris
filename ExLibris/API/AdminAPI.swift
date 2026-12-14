import Foundation

// MARK: - Models

struct AdminUser: Decodable, Identifiable, Hashable {
    let id: String
    let username: String
    let email: String?
    let type: String
    let isActive: Bool
    let isLocked: Bool?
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
    let timeListening: Double?
    let startTime: Double?
    let currentTime: Double?
    let duration: Double?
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
    let createdAt: Double?
    let serverVersion: String?

    var createdDate: Date? { createdAt.map { Date(timeIntervalSince1970: $0 / 1000) } }
}

private struct BackupsResponse: Decodable { let backups: [ServerBackup] }

// MARK: - Endpoints

extension APIClient {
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
            let isActive = true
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

    func createBackup() async throws {
        _ = try await data("POST", "api/backups", timeout: 600)
    }

    func deleteBackup(_ id: String) async throws {
        try await send("DELETE", "api/backups/\(id)")
    }
}
