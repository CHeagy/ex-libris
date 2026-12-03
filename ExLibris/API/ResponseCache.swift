import CryptoKit
import Foundation

/// The last copy of each server response the app has read (libraries, Home, book pages, series,
/// authors, playlists...), kept on disk so the app still has something to show without a connection.
/// It lives in Caches, so the system may clear it when space runs low; it's also cleared on sign-out.
@MainActor
final class ResponseCache {
    static let shared = ResponseCache()

    private let directory: URL

    private init() {
        let caches = FileManager.default.urls(for: .cachesDirectory, in: .userDomainMask)[0]
        directory = caches.appendingPathComponent("responses-3", isDirectory: true)
        // Earlier folders: "responses" (1.4 (30) and before) also saved the account and admin
        // answers, which carry API tokens; "responses-2" (1.4 (31)) named files in a way that no
        // longer matches, so nothing in it would be read again.
        for old in ["responses", "responses-2"] {
            try? FileManager.default.removeItem(at: caches.appendingPathComponent(old, isDirectory: true))
        }
        try? FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
    }

    func data(for key: String) -> Data? {
        try? Data(contentsOf: file(for: key))
    }

    func store(_ data: Data, for key: String) {
        try? data.write(to: file(for: key), options: .atomic)
    }

    func removeAll() {
        try? FileManager.default.removeItem(at: directory)
        try? FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
    }

    /// One file per server and request: the server's whole address (so two servers on one host,
    /// under different paths, stay apart), the path and the sorted query, hashed.
    static func key(server: URL?, path: String, query: [String: String]) -> String {
        let q = query.sorted { $0.key < $1.key }.map { "\($0.key)=\($0.value)" }.joined(separator: "&")
        var base = server?.absoluteString ?? ""
        while base.hasSuffix("/") { base.removeLast() }
        return "\(base)/\(path)?\(q)"
    }

    private func file(for key: String) -> URL {
        let hash = SHA256.hash(data: Data(key.utf8)).map { String(format: "%02x", $0) }.joined()
        return directory.appendingPathComponent(hash + ".json")
    }
}
